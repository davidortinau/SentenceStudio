using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services.Numbers;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>Number Drill on a real device database: the attempt, the mastery fold and the correction.</summary>
public sealed class DeviceNumberSessionServiceTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;

    private static DeviceNumberSessionService Service(DeviceTestDatabase db) => new(db.Databases, db.Scope,
        new DeviceHistoryWriter(db.Databases, db.Scope, NullLogger<DeviceHistoryWriter>.Instance),
        new KoreanNumberItemGenerator(NullLogger<KoreanNumberItemGenerator>.Instance),
        new KoreanNumberAnswerGrader(), NullLogger<DeviceNumberSessionService>.Instance);

    private static NumberSessionRequest Request => new("Counting", "NumberToKorean", 3);

    [Fact]
    public async Task A_session_pads_with_items_from_the_reference_content_and_ends_with_its_summary()
    {
        using var db = new DeviceTestDatabase();
        var service = Service(db);

        var session = await service.StartSessionAsync(Owner, "ko", Request);

        Assert.Equal(3, session.Items.Count);
        Assert.All(session.Items, item => Assert.Equal("Counting", item.ContextCode));
        Assert.Equal(session.SessionId, (await service.EndSessionAsync(session.SessionId)).SessionId);
    }

    [Fact]
    public async Task An_answer_writes_one_attempt_queues_it_and_folds_the_devices_mastery_copy()
    {
        using var db = new DeviceTestDatabase();
        var service = Service(db);
        var session = await service.StartSessionAsync(Owner, "ko", Request);
        var item = session.Items[0];

        var result = await service.SubmitAnswerAsync(Owner, session.SessionId, item, item.CanonicalAnswer, 900);

        Assert.True(result.Grade.IsCorrect);
        Assert.Equal((1, 1), (result.Snapshot.CorrectCount, result.Snapshot.TotalCount));
        var receipt = result.Receipt!;
        var attempts = await db.QueryAsync(Owner, "SELECT \"Id\", \"IsCorrect\", \"UserProfileId\" FROM \"NumberAttempt\"",
            r => (Id: r.Str("Id"), Correct: r.Bool("IsCorrect"), Owner: r.Str("UserProfileId")));
        Assert.Equal([(receipt.AttemptId, true, Owner)], attempts);
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.HistoryAdd, "NumberAttempt", receipt.AttemptId), (queued.Kind, queued.Table, queued.Row));
        // The mastery row is calculated: the device's own copy until the server's arrives.
        Assert.Equal([receipt.MasteryProgressId], await db.ProvisionalAsync(Owner, "NumberMasteryProgress"));
        Assert.Equal(1, (await db.QueryAsync(Owner, "SELECT \"TotalCount\" FROM \"NumberMasteryProgress\"", r => r.Int("TotalCount"))).Single());
    }

    [Fact]
    public async Task A_correction_before_the_answer_is_sent_changes_the_queued_answer_too()
    {
        using var db = new DeviceTestDatabase();
        var service = Service(db);
        var session = await service.StartSessionAsync(Owner, "ko", Request);
        var item = session.Items[0];
        var wrong = await service.SubmitAnswerAsync(Owner, session.SessionId, item, "definitely wrong", 900);
        Assert.False(wrong.Grade.IsCorrect);

        var overridden = await service.OverrideAttemptAsync(Owner, wrong.Receipt!);

        Assert.Equal(NumberOverrideOutcome.Applied, overridden.Outcome);
        Assert.True((await db.QueryAsync(Owner, "SELECT \"IsCorrect\" FROM \"NumberAttempt\"", r => r.Bool("IsCorrect"))).Single());
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        using var data = JsonDocument.Parse(queued.Data);
        Assert.True(FindBool(data.RootElement, "IsCorrect"));
        Assert.Equal(NumberOverrideOutcome.AlreadyCorrect, (await service.OverrideAttemptAsync(Owner, wrong.Receipt!)).Outcome);
    }

    [Fact]
    public async Task A_correction_after_the_answer_was_sent_queues_a_correction_for_the_server()
    {
        using var db = new DeviceTestDatabase();
        var service = Service(db);
        var session = await service.StartSessionAsync(Owner, "ko", Request);
        var wrong = await service.SubmitAnswerAsync(Owner, session.SessionId, session.Items[0], "definitely wrong", 900);
        var attemptId = Assert.Single(await db.OutboxAsync(Owner)).Row;
        // The answer went to the server.
        await db.ExecAsync(Owner, "DELETE FROM \"_sync_outbox\"");

        Assert.Equal(NumberOverrideOutcome.Applied, (await service.OverrideAttemptAsync(Owner, wrong.Receipt!)).Outcome);

        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SentenceStudio.Contracts.Sync.SyncChangeKinds.HistoryCorrect, "NumberAttempt", attemptId),
            (queued.Kind, queued.Table, queued.Row));
        Assert.Equal(NumberOverrideOutcome.AlreadyCorrect, (await service.OverrideAttemptAsync(Owner, wrong.Receipt!)).Outcome);
        Assert.Single(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task A_correction_after_a_sync_replaced_the_mastery_row_still_applies_and_refolds()
    {
        // Seen on the simulator (phase 3): the answer synced, the pull brought the server's mastery
        // row (its own due date and review time), and "I was correct" was refused.
        using var db = new DeviceTestDatabase();
        var service = Service(db);
        var session = await service.StartSessionAsync(Owner, "ko", Request);
        var wrong = await service.SubmitAnswerAsync(Owner, session.SessionId, session.Items[0], "definitely wrong", 900);
        await db.ExecAsync(Owner, "DELETE FROM \"_sync_outbox\"");
        await db.ExecAsync(Owner,
            "UPDATE \"NumberMasteryProgress\" SET \"DueDate\" = '2030-01-01 00:00:00.0000000', \"LastReviewed\" = '2030-01-01 00:00:00.0000000'");

        var overridden = await service.OverrideAttemptAsync(Owner, wrong.Receipt!);

        Assert.Equal(NumberOverrideOutcome.Applied, overridden.Outcome);
        Assert.Equal((1, 1), (overridden.Snapshot!.CorrectCount, overridden.Snapshot.TotalCount));
        var row = (await db.QueryAsync(Owner, "SELECT \"CorrectCount\", \"TotalCount\" FROM \"NumberMasteryProgress\"",
            r => (Correct: r.Int("CorrectCount"), Total: r.Int("TotalCount")))).Single();
        Assert.Equal((1, 1), row);
        Assert.Equal(SyncChangeKinds.HistoryCorrect, Assert.Single(await db.OutboxAsync(Owner)).Kind);
    }

    [Fact]
    public async Task Another_owner_and_a_signed_out_device_write_and_correct_nothing()
    {
        using var db = new DeviceTestDatabase();
        var service = Service(db);
        var session = await service.StartSessionAsync(Owner, "ko", Request);
        var item = session.Items[0];
        var answered = await service.SubmitAnswerAsync(Owner, session.SessionId, item, "wrong", 500);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.StartSessionAsync(Other, "ko", Request));
        Assert.Equal(NumberOverrideOutcome.Refused, (await service.OverrideAttemptAsync(Other, answered.Receipt!)).Outcome);
        db.Scope.Owner = null;
        await Assert.ThrowsAnyAsync<Exception>(() => service.SubmitAnswerAsync(Owner, session.SessionId, item, "x", 500));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.StartSessionAsync(Owner, "ko", Request));
        Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal(1, (await db.QueryAsync(Owner, "SELECT 1 FROM \"NumberAttempt\"", r => 1)).Count);
    }

    [Fact]
    public async Task The_drills_contexts_and_modes_come_from_the_reference_content_and_the_profile_language()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var data = new DeviceNumberDrillData(new SentenceStudio.Native.Device.Stores.DeviceUserProfileStore(
            db.Databases, db.Scope, NullLogger<SentenceStudio.Native.Device.Stores.DeviceUserProfileStore>.Instance));

        Assert.Contains(await data.ListContextsAsync(default), c => c.Code == "Counting");
        Assert.NotEmpty(await data.ListSubModesAsync(default));
        Assert.True(await data.IsKoreanLearnerAsync(Owner, default));
        Assert.False(await data.IsKoreanLearnerAsync(Other, default));
    }

    private static bool FindBool(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == name)
                    return property.Value.GetBoolean();
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    try { return FindBool(property.Value, name); } catch (KeyNotFoundException) { }
            }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                try { return FindBool(item, name); } catch (KeyNotFoundException) { }
        throw new KeyNotFoundException(name);
    }
}
