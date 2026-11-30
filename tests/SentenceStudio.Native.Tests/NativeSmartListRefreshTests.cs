using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 490 on a native head alone: no web visit and no plan made on the server. The device
/// holds Daily Review as it was last synced, and the Resources screen reads it through the real
/// store. Opening Resources brings the list up to date with the learner's progress on the device.
/// </summary>
public sealed class NativeSmartListRefreshTests
{
    private const string UserA = NativeSliceFixture.UserA;
    private const string UserB = NativeSliceFixture.UserB;
    private const string ListA = "daily-review-a";
    private const string ListB = "daily-review-b";
    // The fixture's own day (its IPlanDateContext): "due" is counted from it.
    private static readonly DateTime Today = new(2026, 9, 28, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task OpeningResources_DailyReviewDropsAKnownWordAndTakesADueOne()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        await fixture.SeedAsync(UserB);
        // As synced: each learner's Daily Review still holds a word that is Known by now, and
        // not the word that has come due since.
        await SeedDailyReviewAsync(fixture, UserA, ListA, held: "a-known", due: "a-due", later: "a-later");
        await SeedDailyReviewAsync(fixture, UserB, ListB, held: "b-known", due: "b-due", later: "b-later");
        fixture.Activate(UserA);
        var store = fixture.Provider.GetRequiredService<INativeResourceStore>();

        var opened = await fixture.Resources.LoadListAsync();
        var shown = (await store.GetAsync(UserA, ListA, default))!;

        Assert.Null(opened.ErrorKey);
        Assert.Contains(opened.Items, item => item.Id == ListA);
        Assert.Equal(["a-due"], shown.Vocabulary.Select(word => word.Id).ToArray());
        Assert.Equal(1, shown.VocabularyCount);
        Assert.Equal(["b-known"], await StoredWordsAsync(fixture, ListB));

        // The learner practises on the device (a local write): the due word becomes Known and
        // another comes due. The next time the list is read it follows.
        await ChangeProgressAsync(fixture, "a-due", MakeKnown);
        await ChangeProgressAsync(fixture, "a-later",
            progress => progress.NextReviewDate = Today.AddDays(-2));
        fixture.MarkPendingForTest(UserA);

        await fixture.Resources.LoadListAsync();
        shown = (await store.GetAsync(UserA, ListA, default))!;

        Assert.Equal(["a-later"], shown.Vocabulary.Select(word => word.Id).ToArray());
        Assert.Equal(["b-known"], await StoredWordsAsync(fixture, ListB));
    }

    [Fact]
    public async Task OpeningResources_LeavesAListWithNoRuleAsItIs()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(SmartList("from-a-newer-build", UserA, "NotKnownToThisBuild"));
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                ResourceId = "from-a-newer-build", VocabularyWordId = fixture.WordId(UserA, 0)
            });
            await db.SaveChangesAsync();
        }
        fixture.Activate(UserA);

        var opened = await fixture.Resources.LoadListAsync();

        Assert.Null(opened.ErrorKey);
        Assert.Equal([fixture.WordId(UserA, 0)], await StoredWordsAsync(fixture, "from-a-newer-build"));
    }

    [Fact]
    public async Task ARefreshTheDatabaseRefuses_ShowsTheStoredListsWithTheLoadError_AndRetryRecovers()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        await SeedDailyReviewAsync(fixture, UserA, ListA, held: "a-known", due: "a-due", later: "a-later");
        fixture.Activate(UserA);
        // SQLite refuses the write that takes the now-Known word out of the list.
        Execute(fixture, $"""
            CREATE TRIGGER refuse_unlink BEFORE DELETE ON ResourceVocabularyMapping
            WHEN OLD.ResourceId = '{ListA}'
            BEGIN SELECT RAISE(ABORT, 'refused for the test'); END;
            """);

        var opened = await fixture.Resources.LoadListAsync();

        // What the learner sees: their lists as stored, the load error and Retry (both native
        // views draw the error and the Retry button beside the rows for this state), never the
        // stale list as a successful read.
        Assert.Equal(NativeResourceListPhase.Populated, opened.Phase);
        Assert.Equal("NativeResources_LoadError", opened.ErrorKey);
        Assert.Contains(opened.Items, item => item.Id == ListA);
        Assert.Equal(["a-known"], await StoredWordsAsync(fixture, ListA));
        // Nothing was written, so nothing waits for sync.
        Assert.False(Pending(fixture, UserA));

        // Retry, once the database takes the write.
        Execute(fixture, "DROP TRIGGER refuse_unlink;");
        var retried = await fixture.Resources.LoadListAsync();

        Assert.Equal(NativeResourceListPhase.Populated, retried.Phase);
        Assert.Null(retried.ErrorKey);
        Assert.Equal(["a-due"], await StoredWordsAsync(fixture, ListA));
        Assert.True(Pending(fixture, UserA));
    }

    [Fact]
    public async Task ARefreshThatFailsPartWay_LeavesWhatItStoredWaitingForSync_AlsoAfterAReopen()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        await SeedDailyReviewAsync(fixture, UserA, ListA, held: "a-known", due: "a-due", later: "a-later");
        fixture.Activate(UserA);
        Assert.False(Pending(fixture, UserA));
        // The removal of the Known word is stored; the addition of the due word is refused.
        Execute(fixture, $"""
            CREATE TRIGGER refuse_link BEFORE INSERT ON ResourceVocabularyMapping
            WHEN NEW.ResourceId = '{ListA}'
            BEGIN SELECT RAISE(ABORT, 'refused for the test'); END;
            """);

        var opened = await fixture.Resources.LoadListAsync();

        Assert.Equal("NativeResources_LoadError", opened.ErrorKey);
        Assert.Empty(await StoredWordsAsync(fixture, ListA));
        Assert.True(Pending(fixture, UserA));

        // The app is closed and opened again: the removal is still stored and still waits.
        fixture.Restart();
        fixture.Activate(UserA);
        Assert.Empty(await StoredWordsAsync(fixture, ListA));
        Assert.True(Pending(fixture, UserA));

        Execute(fixture, "DROP TRIGGER refuse_link;");
        var retried = await fixture.Resources.LoadListAsync();

        Assert.Null(retried.ErrorKey);
        Assert.Equal(["a-due"], await StoredWordsAsync(fixture, ListA));
        Assert.True(Pending(fixture, UserA));
    }

    private static bool Pending(NativeSliceFixture fixture, string owner) =>
        fixture.Provider.GetRequiredService<NativePendingWrites>().IsPending(owner);

    private static void Execute(NativeSliceFixture fixture, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={fixture.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void MakeKnown(VocabularyProgress progress)
    {
        progress.MasteryScore = 1f;
        progress.ProductionInStreak = 6;
        progress.TotalAttempts = 20;
        progress.NextReviewDate = Today.AddDays(60);
    }

    private static LearningResource SmartList(string id, string owner, string type) => new()
    {
        Id = id, UserProfileId = owner, Title = "Daily Review", MediaType = "Smart Vocabulary List",
        Language = "Korean", IsSmartResource = true, SmartResourceType = type,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    private static async Task SeedDailyReviewAsync(
        NativeSliceFixture fixture, string owner, string listId, string held, string due, string later)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.LearningResources.Add(SmartList(listId, owner, "DailyReview"));
        foreach (var (id, reviewInDays) in new[] { (held, -2), (due, -2), (later, 30) })
        {
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = id, UserProfileId = owner, TargetLanguageTerm = id, NativeLanguageTerm = "en " + id,
                Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            var progress = new VocabularyProgress
            {
                Id = "progress-" + id, VocabularyWordId = id, UserId = owner, MasteryScore = 0.3f,
                TotalAttempts = 5, CorrectAttempts = 2,
                NextReviewDate = Today.AddDays(reviewInDays),
                ReviewInterval = 1, EaseFactor = 2.5f,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            if (id == held)
                MakeKnown(progress);
            db.VocabularyProgresses.Add(progress);
            // In one of the learner's own resources, as every word that can come due is.
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                ResourceId = fixture.ResourceId(owner), VocabularyWordId = id
            });
        }
        db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
        {
            ResourceId = listId, VocabularyWordId = held
        });
        await db.SaveChangesAsync();
    }

    private static async Task ChangeProgressAsync(
        NativeSliceFixture fixture, string wordId, Action<VocabularyProgress> change)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        change(await db.VocabularyProgresses.SingleAsync(progress => progress.VocabularyWordId == wordId));
        await db.SaveChangesAsync();
    }

    private static async Task<string[]> StoredWordsAsync(NativeSliceFixture fixture, string listId)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(link => link.ResourceId == listId)
            .Select(link => link.VocabularyWordId)
            .OrderBy(id => id)
            .ToArrayAsync();
    }
}
