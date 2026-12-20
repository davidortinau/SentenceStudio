using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// The Study screen's day data (Study dashboard redesign, 2026-12-15): word stage changes and
// the Recent Self study combinations, on real SQLite.
public sealed class NativeStudyDayTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;

    private static NativeDashboardPresenter Board(NativeSliceFixture fixture)
    {
        var dashboard = fixture.Dashboard;
        dashboard.ShowsBothFocuses = true;
        return dashboard;
    }

    private static async Task<List<VocabularyStageChange>> ChangesAsync(NativeSliceFixture fixture, string owner)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner).OrderBy(change => change.ChangedAt).ToListAsync();
    }

    [Fact]
    public async Task SavingProgressRecordsEachStageChangeForItsOwnerOnly()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        var word = fixture.WordId(A, 0);

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // First answer: New to Learning.
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "progress-a-0", UserId = A, VocabularyWordId = word, TotalAttempts = 1, MasteryScore = 0.2f,
            });
            await db.SaveChangesAsync();
            // Tracked and changed: Learning to Known by score.
            var row = await db.VocabularyProgresses.SingleAsync(progress => progress.Id == "progress-a-0");
            row.MasteryScore = 0.9f;
            row.ProductionInStreak = 3;
            row.TotalAttempts = 8;
            await db.SaveChangesAsync();
            // A save that changes nothing about the stage records nothing.
            row.CurrentStreak = 5;
            await db.SaveChangesAsync();
        }
        using (var scope = fixture.Scope())
        {
            // Attached with Update() and no original values (VocabularyProgressRepository.SaveAsync):
            // the stage before is read from the database. Known back to Learning.
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyProgresses.Update(new VocabularyProgress
            {
                Id = "progress-a-0", UserId = A, VocabularyWordId = word, TotalAttempts = 9, MasteryScore = 0.5f,
            });
            await db.SaveChangesAsync();
        }

        var changes = await ChangesAsync(fixture, A);
        Assert.Equal(
            [(VocabularyStage.New, VocabularyStage.Learning), (VocabularyStage.Learning, VocabularyStage.Known),
             (VocabularyStage.Known, VocabularyStage.Learning)],
            changes.Select(change => (change.FromStage, change.ToStage)).ToArray());
        Assert.All(changes, change => Assert.Equal(word, change.VocabularyWordId));
        Assert.Empty(await ChangesAsync(fixture, B));
    }

    [Fact]
    public void TodayCountsWhereTheDayTookEachWord()
    {
        var at = new DateTime(2026, 12, 15, 15, 0, 0, DateTimeKind.Utc);
        var today = NativeDashboardPresenter.Today(
        [
            ("w1", VocabularyStage.New, VocabularyStage.Learning, at),
            ("w1", VocabularyStage.Learning, VocabularyStage.Known, at.AddMinutes(5)),
            ("w2", VocabularyStage.New, VocabularyStage.Learning, at),
            // Known, then back: the day left it where it started.
            ("w3", VocabularyStage.Learning, VocabularyStage.Known, at),
            ("w3", VocabularyStage.Known, VocabularyStage.Learning, at.AddMinutes(1)),
            // Down only.
            ("w4", VocabularyStage.Known, VocabularyStage.Learning, at),
        ]);
        Assert.Equal(new NativeStudyToday(Known: 1, MovedUp: 2), today);
        Assert.False(NativeDashboardPresenter.Today([]).HasStudied);
    }

    [Fact]
    public async Task TheHeaderCountsOnlyTodaysChangesOfTheOwnerInTheTargetLanguage()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        DateTime dayStart;
        using (var lease = fixture.PlanLease(A))
            dayStart = lease.DayStartUtc;
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // A German word of the same owner: not counted while studying Korean.
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "word-german", UserProfileId = A, TargetLanguageTerm = "der Kaffee",
                NativeLanguageTerm = "coffee", Language = "German",
            });
            VocabularyStageChange Change(string id, string owner, string word, VocabularyStage from,
                VocabularyStage to, DateTime at) => new()
            {
                Id = id, UserProfileId = owner, VocabularyWordId = word, FromStage = from, ToStage = to, ChangedAt = at,
            };
            db.VocabularyStageChanges.AddRange(
                Change("c1", A, fixture.WordId(A, 0), VocabularyStage.Learning, VocabularyStage.Known, dayStart.AddHours(1)),
                Change("c2", A, fixture.WordId(A, 1), VocabularyStage.New, VocabularyStage.Learning, dayStart.AddMinutes(-1)),
                Change("c3", B, fixture.WordId(B, 0), VocabularyStage.New, VocabularyStage.Learning, dayStart.AddHours(1)),
                Change("c4", A, "word-german", VocabularyStage.New, VocabularyStage.Learning, dayStart.AddHours(1)));
            await db.SaveChangesAsync();
        }
        fixture.Activate(A);

        var state = await Board(fixture).LoadAsync();

        Assert.Equal(new NativeStudyToday(Known: 1, MovedUp: 1), state.StudyToday);
    }

    [Fact]
    public async Task StudyingACombinationPutsItAtTheTopOfRecentOnceForItsOwnerAndLanguage()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        fixture.Activate(A);
        var board = Board(fixture);
        await board.LoadAsync();
        var resource = fixture.ResourceId(A);
        NativeQuizLaunch Launch(params string[] resources) =>
            new(A, new DateOnly(2026, 12, 15), string.Empty, [.. resources], null, []);

        await board.RecordSelfStudyAsync(Launch(resource));
        await board.RecordSelfStudyAsync(Launch(resource));
        // Another owner's launch is not recorded under this owner.
        await board.RecordSelfStudyAsync(Launch(resource) with { UserId = B });

        Assert.Equal([SyncIds.SelfStudyRecent(A, "Korean", [resource], null)],
            board.State.RecentSelfStudy.Select(row => row.Id).ToArray());
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rows = await db.SelfStudyRecents.AsNoTracking().ToListAsync();
            var row = Assert.Single(rows);
            Assert.Equal(A, row.UserProfileId);
            Assert.Equal("Korean", row.Language);
            Assert.Equal(resource, row.ResourceIds);
            // Another language's combinations are not listed.
            db.SelfStudyRecents.Add(new SelfStudyRecent
            {
                Id = "other-language", UserProfileId = A, Language = "Japanese", ResourceIds = resource,
                LastStudiedAt = DateTime.UtcNow.AddMinutes(1), CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // A later load reads the same from the table; tapping the row makes it the choice.
        fixture.Restart();
        fixture.Activate(A);
        var reloaded = Board(fixture);
        var state = await reloaded.LoadAsync();
        var recent = Assert.Single(state.RecentSelfStudy);
        var chosen = reloaded.SelectRecent(recent.Id);
        Assert.Equal(NativeDashboardMode.ChooseOwn, chosen.Mode);
        Assert.Equal([resource], chosen.ChooseOwn!.SelectedResourceIds.ToArray());
    }

    [Fact]
    public void RecentIdsMatchTheWrittenContract()
    {
        // docs/sync-all-tables-plan.md, "Study dashboard": every client builds the same ID.
        Assert.Equal("ss:32f5186a2dfb67f8bcde46776d36093b",
            SyncIds.SelfStudyRecent("owner-1", "Korean", ["res-b", " res-a", "res-b"], null));
        Assert.Equal("ss:bd3f605abdbcbf07bc9ce9cdc7133edc",
            SyncIds.SelfStudyRecent("owner-1", "Korean", [], "skill-1"));
        Assert.Throws<ArgumentException>(() => SyncIds.SelfStudyRecent("owner-1", "Korean", [], null));
    }

    // The web and the MAUI apps record a Self study launch through the same shared write
    // (StudyDayData); the row is in this device's Recent list once it syncs here.
    [Fact]
    public async Task ACombinationRecordedByTheSharedWriteIsInTheOwnersRecentList()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        var resource = fixture.ResourceId(A);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await StudyDayQueries.RecordSelfStudyAsync(db, A, [resource], null, DateTime.UtcNow);
            await StudyDayQueries.RecordSelfStudyAsync(db, B, [fixture.ResourceId(B)], null, DateTime.UtcNow);
        }
        fixture.Activate(A);

        var state = await Board(fixture).LoadAsync();

        var recent = Assert.Single(state.RecentSelfStudy);
        Assert.Equal(SyncIds.SelfStudyRecent(A, "Korean", [resource], null), recent.Id);
        Assert.Equal([resource], recent.ResourceIds.ToArray());
    }
}
