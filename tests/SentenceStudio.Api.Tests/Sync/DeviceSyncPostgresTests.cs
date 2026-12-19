using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The device sync endpoints on PostgreSQL with the change-log migration applied: each learner
/// pulls only their own rows, and a push never writes another learner's rows. Skips without a
/// scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class DeviceSyncPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Each_learner_pulls_only_their_own_rows_in_a_full_copy_and_afterwards()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_pull");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var (wordA, wordB) = await SeedAsync(harness, a, b);

        var full = await PullAllAsync(harness, a, 0);
        full.Rows.Should().Contain(row => row.Table == "VocabularyWord" && row.Id == wordA);
        full.Rows.Should().NotContain(row => row.Id == wordB || row.Id == b);
        full.Rows.Select(row => row.Row!.Value.GetRawText()).Should().NotContain(text => text.Contains(b));
        var position = full.Position;

        // A change to each learner's word: A's next pull brings only A's.
        await using (var db = harness.NewContext())
        {
            await db.VocabularyWords.Where(w => w.Id == wordA || w.Id == wordB)
                .ExecuteUpdateAsync(set => set.SetProperty(w => w.NativeLanguageTerm, "changed"));
        }
        var next = await PullAllAsync(harness, a, position);
        next.Rows.Select(row => row.Id).Should().Equal(wordA);
        next.Position.Should().BeGreaterThan(position);

        var other = await PullAllAsync(harness, b, 0);
        other.Rows.Should().Contain(row => row.Id == wordB);
        other.Rows.Should().NotContain(row => row.Id == wordA || row.Id == a);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_push_never_writes_another_learners_rows_and_a_resend_changes_nothing()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_push");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var (wordA, wordB) = await SeedAsync(harness, a, b);
        var settingB = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.LearnerSettings.Add(new LearnerSetting
            {
                Id = settingB, UserProfileId = b, Language = "Korean", Name = "quiz.mode", Value = "b", UpdatedAt = Monday,
            });
            await db.SaveChangesAsync();
        }

        var request = new SyncPushRequest("device-a",
        [
            Upsert("1", "LearnerSetting", settingB, new { Value = "taken" }),
            Upsert("2", "LearnerSetting", Guid.NewGuid().ToString(),
                new { UserProfileId = b, Language = "Korean", Name = "x", Value = "given", UpdatedAt = Monday }),
            Upsert("3", "VocabularyWord", wordA, new { NativeLanguageTerm = "edited" }),
            Attempt("4", wordB),
            Attempt("5", wordA),
        ]);

        var first = await PushAsync(harness, a, request);
        first.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused,
            SyncPushStatus.Refused, SyncPushStatus.Applied);
        var again = await PushAsync(harness, a, request);
        // A refusal records nothing, so the same change is refused again; an applied one is not applied twice.
        again.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused,
            SyncPushStatus.Refused, SyncPushStatus.Duplicate);

        await using var check = harness.NewContext();
        (await check.LearnerSettings.SingleAsync(s => s.Id == settingB)).Value.Should().Be("b");
        (await check.LearnerSettings.CountAsync(s => s.UserProfileId == b)).Should().Be(1);
        (await check.VocabularyWords.SingleAsync(w => w.Id == wordA)).NativeLanguageTerm.Should().Be("n");
        (await check.VocabularyProgresses.CountAsync(p => p.VocabularyWordId == wordB)).Should().Be(0);
        var progress = await check.VocabularyProgresses.SingleAsync(p => p.VocabularyWordId == wordA);
        progress.UserId.Should().Be(a);
        progress.TotalAttempts.Should().Be(1);
        (await check.VocabularyLearningContexts.CountAsync(c => c.VocabularyProgressId == progress.Id)).Should().Be(1);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_plan_day_arrives_as_a_midnight_time_like_every_other_time()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_dates");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var plan = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.DailyPlans.Add(new DailyPlan { Id = plan, UserProfileId = a, Date = new DateTime(2026, 12, 19), CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }

        var pulled = await PullAllAsync(harness, a, 0);

        pulled.Rows.Single(row => row.Id == plan).Row!.Value.GetProperty("Date").GetString()
            .Should().Be("2026-12-19T00:00:00");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_refused_row_change_brings_back_the_servers_copy_and_a_bad_value_is_refused_not_failed()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_refusal");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var kept = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.DailyPlans.Add(new DailyPlan { Id = kept, UserProfileId = a, Date = new DateTime(2026, 12, 19), CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var second = Guid.NewGuid().ToString();

        var response = await PushAsync(harness, a, new SyncPushRequest("device-a",
        [
            // A second plan for a day that has one: the server has no row with this ID.
            Upsert("c1", "DailyPlan", second, new { Date = "2026-12-19 00:00:00.0000000", CreatedAt = Monday, UpdatedAt = Monday }),
            // A value of the wrong kind for an existing row: refused, and the server's row comes back.
            Upsert("c2", "DailyPlan", kept, new { CreatedAt = "not a time" }),
        ]));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Refused, SyncPushStatus.Refused);
        response.Results[0].Current.Should().BeEquivalentTo(new SyncPulledRow("DailyPlan", second, null));
        response.Results[1].Current!.Row!.Value.GetProperty("Id").GetString().Should().Be(kept);
        response.Results[1].Current!.Row!.Value.GetProperty("Date").GetString().Should().Be("2026-12-19T00:00:00");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_change_naming_some_fields_of_a_stored_row_sets_only_those()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_partial");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var session = "as:" + Guid.NewGuid().ToString("N");

        var response = await PushAsync(harness, a, new SyncPushRequest("device-a",
        [
            Upsert("c1", "ActivitySession", session, new
            {
                UserId = a, ActivityType = "VocabularyReview", LaunchContextKey = "plan", StateJson = "{}",
                Status = "InProgress", StartedAt = Monday, UpdatedAt = Monday, CompletedAt = (DateTime?)null,
            }),
            // What a snapshot sends: the fields it changed, not the NOT NULL ones it left alone.
            Upsert("c2", "ActivitySession", session, new { StateJson = "{\"turn\":2}", UpdatedAt = Monday.AddMinutes(1) }),
        ]));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied);
        await using var db = harness.NewContext();
        var stored = await db.ActivitySessions.AsNoTracking().SingleAsync(row => row.Id == session);
        stored.ActivityType.Should().Be("VocabularyReview");
        stored.StateJson.Should().Be("{\"turn\":2}");
        stored.UpdatedAt.ToUniversalTime().Should().Be(Monday.AddMinutes(1));
    }

    private static async Task<(string WordA, string WordB)> SeedAsync(
        ApplicationOperationPostgresHarness harness, string a, string b)
    {
        await using var db = harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = a, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English" });
        db.UserProfiles.Add(new UserProfile { Id = b, Name = "B", TargetLanguage = "Korean", NativeLanguage = "English" });
        var wordA = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = a, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday };
        var wordB = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = b, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday };
        db.VocabularyWords.AddRange(wordA, wordB);
        await db.SaveChangesAsync();
        return (wordA.Id, wordB.Id);
    }

    private static async Task<SyncPullResponse> PullAllAsync(ApplicationOperationPostgresHarness harness, string owner, long position)
    {
        var rows = new List<SyncPulledRow>();
        string? cursor = null;
        while (true)
        {
            await using var db = harness.NewContext();
            var page = await DeviceSyncEndpoints.PullAsync(db, owner, new SyncPullRequest(position, cursor, 50),
                CancellationToken.None);
            rows.AddRange(page.Rows);
            position = page.Position;
            cursor = page.Cursor;
            if (!page.More)
                return page with { Rows = rows };
        }
    }

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness, string owner,
        SyncPushRequest request)
    {
        await using var db = harness.NewContext();
        return await DeviceSyncEndpoints.PushAsync(db, owner, request, NullLogger.Instance, CancellationToken.None);
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static SyncPushedChange Upsert(string id, string table, string rowId, object fields) =>
        new($"change-{id}-{Guid.NewGuid():N}", SyncChangeKinds.RowUpsert,
            JsonSerializer.SerializeToElement(new { table, id = rowId, fields = JsonSerializer.SerializeToElement(fields) }, Web),
            Monday);

    private static SyncPushedChange Attempt(string id, string word) =>
        new($"change-{id}-{Guid.NewGuid():N}", SyncChangeKinds.VocabularyAttempt,
            JsonSerializer.SerializeToElement(new SyncVocabularyAttempt(Guid.NewGuid().ToString(), word, "VocabularyQuiz",
                "Text", true, 1f, null, null, "t", "t", 1200, null, null, Monday), Web),
            Monday);
}
