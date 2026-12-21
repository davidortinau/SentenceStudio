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
    public async Task A_copy_of_named_tables_brings_only_those_tables_rows()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_tables");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var (wordA, _) = await SeedAsync(harness, a, b);
        await using (var db = harness.NewContext())
        {
            db.UserActivities.Add(new UserActivity { Id = "ua-a", UserProfileId = a, Activity = "Cloze", CreatedAt = Monday, UpdatedAt = Monday });
            db.UserActivities.Add(new UserActivity { Id = "ua-b", UserProfileId = b, Activity = "Cloze", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }

        var rows = new List<SyncPulledRow>();
        string? cursor = null;
        while (true)
        {
            await using var db = harness.NewContext();
            var page = await DeviceSyncEndpoints.PullAsync(db, a,
                new SyncPullRequest(0, cursor, 1, ["UserActivity", "VocabularyWord"]), CancellationToken.None);
            rows.AddRange(page.Rows);
            cursor = page.Cursor;
            if (!page.More)
                break;
        }

        rows.Select(row => (row.Table, row.Id)).Should().BeEquivalentTo(
            [("VocabularyWord", wordA), ("UserActivity", "ua-a")]);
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

        var request = new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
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

        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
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
    public async Task A_message_whose_conversation_has_not_arrived_is_refused_without_removing_the_devices_copy()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_parent");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var (deleted, theirs, stored) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var storedMessage = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.Conversations.AddRange(
                new Conversation { Id = deleted, UserProfileId = a, Language = "Korean", CreatedAt = Monday },
                new Conversation { Id = theirs, UserProfileId = b, Language = "Korean", CreatedAt = Monday },
                new Conversation { Id = stored, UserProfileId = a, Language = "Korean", CreatedAt = Monday });
            db.ConversationChunks.Add(new ConversationChunk
            {
                Id = storedMessage, ConversationId = stored, UserProfileId = a, Text = "서버", SentTime = Monday,
            });
            await db.SaveChangesAsync();
        }
        var removed = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
            [Delete("d", "Conversation", deleted, Monday.AddHours(1))]));
        removed.Results.Single().Status.Should().Be(SyncPushStatus.Applied);

        object Message(string conversation) =>
            new { SentTime = Monday.AddHours(2), ConversationId = conversation, Role = 0, Text = "안녕", Comprehension = 0.0 };
        var (early, late, stranger) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            // Its conversation is queued behind it on the device: the device keeps the message.
            Upsert("c1", "ConversationChunk", early, Message(Guid.NewGuid().ToString())),
            // The learner deleted the conversation: the message goes too.
            Upsert("c2", "ConversationChunk", late, Message(deleted)),
            // Another learner's conversation: refused, and whether it exists is not told.
            Upsert("c3", "ConversationChunk", stranger, Message(theirs)),
            // A stored message moved to an unknown conversation: the server's copy comes back.
            Upsert("c4", "ConversationChunk", storedMessage, Message(Guid.NewGuid().ToString())),
        ]));

        response.Results.Select(result => result.Status).Should().AllBe(SyncPushStatus.Refused);
        response.Results[0].Current.Should().BeNull();
        response.Results[1].Current.Should().BeEquivalentTo(new SyncPulledRow("ConversationChunk", late, null));
        response.Results[2].Current.Should().BeNull();
        response.Results[3].Current!.Row!.Value.GetProperty("ConversationId").GetString().Should().Be(stored);
        await using (var db = harness.NewContext())
        {
            (await db.ConversationChunks.CountAsync(c => c.Id == early || c.Id == late || c.Id == stranger))
                .Should().Be(0);
            (await db.ConversationChunks.SingleAsync(c => c.Id == storedMessage)).ConversationId.Should().Be(stored);
        }

        // Once its conversation arrives, the same message is kept.
        var conversation = Guid.NewGuid().ToString();
        var arrived = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            Upsert("c5", "Conversation", conversation, new { CreatedAt = Monday, Language = "Korean" }),
            Upsert("c6", "ConversationChunk", early, Message(conversation)),
        ]));
        arrived.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_change_naming_some_fields_of_a_stored_row_sets_only_those()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_partial");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var session = "as:" + Guid.NewGuid().ToString("N");

        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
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

    [ApplicationOperationPostgresFact]
    public async Task The_later_edit_is_kept_and_an_older_one_brings_back_the_servers_row()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_later");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var setting = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.LearnerSettings.Add(new LearnerSetting
            {
                Id = setting, UserProfileId = a, Language = "Korean", Name = "quiz.mode", Value = "web", UpdatedAt = Monday.AddMinutes(10),
            });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            // Made offline before the web's edit: the web's stays.
            Upsert("old", "LearnerSetting", setting, new { Value = "offline", UpdatedAt = Monday.AddMinutes(5) }),
            // No change time named: the change's own time (Monday) is older too.
            Upsert("untimed", "LearnerSetting", setting, new { Value = "untimed" }),
            Upsert("new", "LearnerSetting", setting, new { Value = "later", UpdatedAt = Monday.AddMinutes(20) }),
        ]));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Applied);
        response.Results[0].Current!.Row!.Value.GetProperty("Value").GetString().Should().Be("web");
        await using var check = harness.NewContext();
        (await check.LearnerSettings.SingleAsync(row => row.Id == setting)).Value.Should().Be("later");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_lookup_keeps_its_first_time_when_a_later_copy_arrives()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_lookup");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var id = "lk:" + Guid.NewGuid().ToString("N");
        await using (var db = harness.NewContext())
        {
            db.VocabularyLookups.Add(new VocabularyLookup
            {
                Id = id, UserProfileId = a, Text = "사과", Translation = "apple", Language = "Korean", Activity = "Reading",
                FirstLookedUpAt = Monday, LastLookedUpAt = Monday,
            });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            Upsert("1", "VocabularyLookup", id, new { FirstLookedUpAt = Monday.AddDays(1), LastLookedUpAt = Monday.AddDays(1), Activity = "Quiz" }),
        ]));

        response.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        await using var check = harness.NewContext();
        var stored = await check.VocabularyLookups.AsNoTracking().SingleAsync(row => row.Id == id);
        stored.FirstLookedUpAt.ToUniversalTime().Should().Be(Monday);
        stored.LastLookedUpAt.ToUniversalTime().Should().Be(Monday.AddDays(1));
        stored.Activity.Should().Be("Quiz");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_delete_is_remembered_so_an_older_edit_does_not_bring_the_row_back()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_delete");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var (mine, edited, theirs) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.StreamHistories.AddRange(
                new StreamHistory { Id = mine, UserProfileId = a, Phrase = "p", CreatedAt = Monday, UpdatedAt = Monday },
                new StreamHistory { Id = edited, UserProfileId = a, Phrase = "p", CreatedAt = Monday, UpdatedAt = Monday.AddHours(2) },
                new StreamHistory { Id = theirs, UserProfileId = b, Phrase = "p", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var position = (await PullAllAsync(harness, a, 0)).Position;

        var deletes = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            Delete("1", "StreamHistory", mine, Monday.AddHours(1)),
            // Edited elsewhere after this device deleted it: the edit is kept.
            Delete("2", "StreamHistory", edited, Monday.AddHours(1)),
            Delete("3", "StreamHistory", theirs, Monday.AddHours(1)),
        ]));
        deletes.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused);
        deletes.Results[1].Current!.Row.Should().NotBeNull();
        deletes.Results[2].Current!.Row.Should().BeNull();

        // Another device pulls the delete.
        (await PullAllAsync(harness, a, position)).Rows.Should().ContainSingle(row => row.Id == mine && row.Row == null);

        var full = new { UserProfileId = a, Phrase = "p", CreatedAt = Monday };
        var revive = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
        [
            // An edit made before the delete, sent after it: the row stays deleted.
            Upsert("4", "StreamHistory", mine, new { full.UserProfileId, full.Phrase, full.CreatedAt, Duration = 0, UpdatedAt = Monday.AddMinutes(30) }),
            // An edit made after the delete brings it back.
            Upsert("5", "StreamHistory", mine, new { full.UserProfileId, full.Phrase, full.CreatedAt, Duration = 0, UpdatedAt = Monday.AddHours(3) }),
        ]));
        revive.Results.Select(result => result.Status).Should().Equal([SyncPushStatus.Refused, SyncPushStatus.Applied], revive.Results[1].Reason);
        revive.Results[0].Current.Should().BeEquivalentTo(new SyncPulledRow("StreamHistory", mine, null));

        await using var check = harness.NewContext();
        (await check.StreamHistories.CountAsync(row => row.Id == mine || row.Id == edited || row.Id == theirs)).Should().Be(3);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_web_delete_is_in_the_same_log_so_an_older_device_edit_does_not_bring_the_row_back()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_webdelete");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var row = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.StreamHistories.Add(new StreamHistory { Id = row, UserProfileId = a, Phrase = "p", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        // Deleted on the web (EF): the deletion log's trigger records it with the server's time.
        await using (var db = harness.NewContext())
        {
            db.StreamHistories.Remove(await db.StreamHistories.SingleAsync(item => item.Id == row));
            await db.SaveChangesAsync();
        }

        var later = DateTime.UtcNow.AddMinutes(5);
        var fields = new { UserProfileId = a, Phrase = "p", CreatedAt = Monday, Duration = 0 };
        var pushed = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            // Edited offline before the web delete: the row stays deleted.
            Upsert("1", "StreamHistory", row, new { fields.UserProfileId, fields.Phrase, fields.CreatedAt, fields.Duration, UpdatedAt = Monday.AddHours(1) }),
        ]));
        pushed.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        pushed.Results.Single().Current.Should().BeEquivalentTo(new SyncPulledRow("StreamHistory", row, null));

        // Another learner's device cannot claim the deleted row's ID.
        var other = await PushAsync(harness, b, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
        [
            Upsert("2", "StreamHistory", row, new { UserProfileId = b, fields.Phrase, fields.CreatedAt, fields.Duration, UpdatedAt = later }),
        ]));
        other.Results.Single().Status.Should().Be(SyncPushStatus.Refused);

        // An edit made after the delete brings it back.
        var revived = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            Upsert("3", "StreamHistory", row, new { fields.UserProfileId, fields.Phrase, fields.CreatedAt, fields.Duration, UpdatedAt = later }),
        ]));
        revived.Results.Single().Status.Should().Be(SyncPushStatus.Applied, revived.Results.Single().Reason);

        // A device delete records the device's time on the log row its own delete wrote.
        var deleted = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            Delete("4", "StreamHistory", row, later.AddMinutes(1)),
        ]));
        deleted.Results.Single().Status.Should().Be(SyncPushStatus.Applied, deleted.Results.Single().Reason);
        await using var check = harness.NewContext();
        var log = await check.Database.SqlQueryRaw<DeletionLogRow>(
            """
            SELECT "OwnerId", "ChangedAt" FROM "SyncDeletion"
            WHERE "TableName" = 'StreamHistory' AND "RowId" = {0} ORDER BY "Id"
            """, row).ToListAsync();
        log.Should().HaveCount(2);
        log[0].ChangedAt.Should().BeNull();
        log[1].OwnerId.Should().Be(a);
        log[1].ChangedAt!.Value.ToUniversalTime().Should().BeCloseTo(later.AddMinutes(1), TimeSpan.FromMilliseconds(1));
    }

    private sealed class DeletionLogRow
    {
        public string? OwnerId { get; set; }
        public DateTime? ChangedAt { get; set; }
    }

    [ApplicationOperationPostgresFact]
    public async Task The_first_plan_for_a_day_stands_and_the_other_device_takes_it()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_planday");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var day = new DateTime(2026, 12, 19);
        var planId = SentenceStudio.Services.SyncIds.DailyPlan(a, day, "korean");
        object Plan(DateTime made, string strategy) => new
        {
            UserProfileId = a, Date = "2026-12-19 00:00:00.0000000", Language = "korean", GeneratedAtUtc = made,
            Strategy = strategy, CreatedAt = made, UpdatedAt = made,
        };

        var first = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A, [Upsert("a", "DailyPlan", planId, Plan(Monday, "first"))]));
        // The second device planned the same day offline, later: same ID, its own creation.
        var second = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
            [Upsert("b", "DailyPlan", planId, Plan(Monday.AddMinutes(5), "second"))]));
        // The first device sends its own plan again (its answer was lost): the same creation.
        var resent = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
            [Upsert("a2", "DailyPlan", planId, Plan(Monday, "first"))]));

        first.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        second.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        second.Results.Single().Current!.Row!.Value.GetProperty("Strategy").GetString().Should().Be("first");
        resent.Results.Single().Status.Should().Be(SyncPushStatus.Applied);

        // A plan the web made for another language under its own ID: a device's plan for that day
        // and language is refused and the web's comes back in its place.
        var webPlan = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.DailyPlans.Add(new DailyPlan { Id = webPlan, UserProfileId = a, Date = day, Language = "german", Strategy = "web", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var german = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
        [
            Upsert("g", "DailyPlan", SentenceStudio.Services.SyncIds.DailyPlan(a, day, "german"), new
            {
                UserProfileId = a, Date = "2026-12-19 00:00:00.0000000", Language = "german", GeneratedAtUtc = Monday,
                Strategy = "device", CreatedAt = Monday, UpdatedAt = Monday,
            }),
        ]));
        german.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        german.Results.Single().Current!.Id.Should().Be(webPlan);
    }

    [ApplicationOperationPostgresFact]
    public async Task Time_on_a_plan_item_from_two_devices_adds_up_and_the_first_completion_time_stays()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_minutes");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var day = new DateTime(2026, 12, 19);
        var serverRow = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.DailyPlanCompletions.Add(new DailyPlanCompletion
            {
                Id = serverRow, UserProfileId = a, Date = day, PlanItemId = "item", ActivityType = "VocabularyReview",
                EstimatedMinutes = 10, MinutesSpent = 2, CreatedAt = Monday, UpdatedAt = Monday,
            });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
        [
            // The devices' rows have their own IDs; the item is found by day and plan item.
            Progress("1", "dc:device-a", day, "item", 4, completed: false, Monday.AddMinutes(10)),
            Progress("2", "dc:device-b", day, "item", 5, completed: true, Monday.AddMinutes(30)),
            Progress("3", "dc:device-a", day, "item", 1, completed: true, Monday.AddMinutes(20)),
            Progress("4", "dc:device-a", day, "no-such-item", 1, completed: false, Monday),
            Progress("5", "dc:device-a", day, "item", -3, completed: false, Monday),
            // A total would overwrite the other device's time: never set on a stored row.
            Upsert("6", "DailyPlanCompletion", serverRow, new { MinutesSpent = 1, UpdatedAt = Monday.AddHours(1) }),
        ]));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied,
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused);
        response.Results[3].Current.Should().BeEquivalentTo(new SyncPulledRow("DailyPlanCompletion", "dc:device-a", null));
        await using var check = harness.NewContext();
        var stored = await check.DailyPlanCompletions.AsNoTracking().SingleAsync(row => row.Id == serverRow);
        stored.MinutesSpent.Should().Be(12);
        stored.IsCompleted.Should().BeTrue();
        stored.CompletedAt!.Value.ToUniversalTime().Should().Be(Monday.AddMinutes(20));
    }

    [ApplicationOperationPostgresFact]
    public async Task Another_run_of_the_same_launch_is_kept_as_its_own_record()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_runs");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, a, b);
        var run = "as:" + Guid.NewGuid().ToString("N");
        object Run(DateTime started, DateTime saved, string state) => new
        {
            UserId = a, ActivityType = "VocabularyReview", LaunchContextKey = "plan", StateJson = state,
            Status = "InProgress", StartedAt = started, UpdatedAt = saved, CompletedAt = (DateTime?)null,
        };

        var stored = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A,
            [Upsert("1", "ActivitySession", run, Run(Monday, Monday.AddMinutes(10), "{\"device\":\"a\"}"))]));
        // Device B started its own run of the launch earlier and saved it before A's last save: A's stays.
        var older = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.B,
            [Upsert("2", "ActivitySession", run, Run(Monday.AddMinutes(1), Monday.AddMinutes(5), "{\"device\":\"b\"}"))]));
        // Device C's run was saved last: it takes the row, and A's run is kept as a record.
        var newer = await PushAsync(harness, a, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.C,
            [Upsert("3", "ActivitySession", run, Run(Monday.AddMinutes(2), Monday.AddMinutes(20), "{\"device\":\"c\"}"))]));

        stored.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        older.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        older.Results.Single().Current!.Row!.Value.GetProperty("StateJson").GetString().Should().Contain("\"a\"");
        newer.Results.Single().Status.Should().Be(SyncPushStatus.Applied);

        await using var check = harness.NewContext();
        var rows = await check.ActivitySessions.AsNoTracking().Where(row => row.UserId == a).ToListAsync();
        rows.Single(row => row.Id == run).StateJson.Should().Contain("\"c\"");
        rows.Single(row => row.Id == SentenceStudio.Services.SyncIds.ActivitySessionRecord(run, Monday.AddMinutes(1)))
            .Should().Match<ActivitySession>(row => row.StateJson.Contains("\"b\"") && row.Status == ActivitySessionStatus.Abandoned);
        rows.Single(row => row.Id == SentenceStudio.Services.SyncIds.ActivitySessionRecord(run, Monday))
            .Should().Match<ActivitySession>(row => row.StateJson.Contains("\"a\"") && row.Status == ActivitySessionStatus.Abandoned);
        rows.Should().HaveCount(3);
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

    private static SyncPushedChange Delete(string id, string table, string rowId, DateTime at) =>
        new($"change-{id}-{Guid.NewGuid():N}", SyncChangeKinds.RowDelete,
            JsonSerializer.SerializeToElement(new SyncRowDelete(table, rowId), Web), at);

    private static SyncPushedChange Progress(string id, string rowId, DateTime day, string item, int minutes,
        bool completed, DateTime at) =>
        new($"change-{id}-{Guid.NewGuid():N}", SyncChangeKinds.PlanProgress,
            JsonSerializer.SerializeToElement(new SyncPlanProgress(rowId, day, item, minutes, completed), Web), at);

    private static SyncPushedChange Attempt(string id, string word) =>
        new($"change-{id}-{Guid.NewGuid():N}", SyncChangeKinds.VocabularyAttempt,
            JsonSerializer.SerializeToElement(new SyncVocabularyAttempt(Guid.NewGuid().ToString(), word, "VocabularyQuiz",
                "Text", true, 1f, null, null, "t", "t", 1200, null, null, Monday), Web),
            Monday);
}
