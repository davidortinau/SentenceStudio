using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Tests.Device.Study;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Quiz;

/// <summary>
/// The learner writes a device build makes outside an answer, on a real device database: what
/// each writes here and the change it queues for the server.
/// </summary>
public sealed class DeviceLearnerWritesTests
{
    private const string Owner = StudyDeviceHarness.OwnerA;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Mark_Known_marks_the_devices_progress_and_queues_the_mark_under_the_word()
    {
        using var harness = new StudyDeviceHarness();
        await SeedAsync(harness, "LearnerLed");
        var writes = Writes(harness);

        var result = await writes.MarkKnownAsync("word", Owner, CancellationToken.None);
        var notMine = await writes.MarkKnownAsync("other", Owner, CancellationToken.None);

        Assert.Equal(1, result.Changed);
        Assert.Equal("Vocabulary_MarkRefusedNotYours", notMine.RefusalKey);
        var progress = await harness.QueryAsync(Owner,
            "SELECT \"Id\", \"VerificationState\", \"IsUserDeclared\" FROM \"VocabularyProgress\" WHERE \"VocabularyWordId\" = 'word'",
            r => (Id: r.Str("Id"), State: (VerificationStatus)r.Int("VerificationState"), Declared: r.Bool("IsUserDeclared")));
        var row = Assert.Single(progress);
        Assert.True(VocabularyKnownRule.IsKnownMark(row.State));
        // Calculated by the device for now: provisional, never queued as a row.
        Assert.Single(await harness.QueryAsync(Owner,
            "SELECT 1 FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyProgress' AND \"Id\" = @id",
            r => 1, ("@id", row.Id)));
        var queued = Assert.Single(await Outbox(harness));
        Assert.Equal((SyncChangeKinds.VocabularyMark, "VocabularyProgress", "word"), (queued.Kind, queued.Table, queued.Row));
        var mark = JsonSerializer.Deserialize<SyncVocabularyMark>(queued.Data, Web)!;
        Assert.Equal(["word"], mark.WordIds);
        Assert.Equal(SyncVocabularyMarks.Known, mark.Mark);
    }

    [Fact]
    public async Task Mark_Known_is_refused_in_Practice_led_and_writes_nothing()
    {
        using var harness = new StudyDeviceHarness();
        await SeedAsync(harness, "PracticeLed");

        var result = await Writes(harness).MarkKnownAsync("word", Owner, CancellationToken.None);

        Assert.Equal("Vocabulary_MarkKnownPracticeLed", result.RefusalKey);
        Assert.Empty(await Outbox(harness));
        Assert.Empty(await harness.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyProgress\"", r => 1));
    }

    [Fact]
    public async Task The_photo_text_choice_is_saved_and_queued_as_a_profile_field_with_its_old_value()
    {
        using var harness = new StudyDeviceHarness();
        await SeedAsync(harness, "LearnerLed");
        var writes = Writes(harness);

        Assert.True(await writes.SaveShowTextWithPhotoAsync(Owner, true));
        // The same choice again changes nothing and queues nothing.
        Assert.True(await writes.SaveShowTextWithPhotoAsync(Owner, true));
        Assert.False(await writes.SaveShowTextWithPhotoAsync(string.Empty, false));

        Assert.Equal([true], await harness.QueryAsync(Owner,
            "SELECT \"VocabQuizShowTextWithPhoto\" FROM \"UserProfile\"", r => r.Bool("VocabQuizShowTextWithPhoto")));
        var queued = Assert.Single(await Outbox(harness));
        Assert.Equal((SyncChangeKinds.ProfileUpdate, "UserProfile", Owner), (queued.Kind, queued.Table, queued.Row));
        var update = JsonSerializer.Deserialize<SyncFieldsUpdate>(queued.Data, Web)!;
        Assert.Equal(Owner, update.Id);
        Assert.True(update.Fields.GetProperty("VocabQuizShowTextWithPhoto").GetBoolean());
        Assert.False(update.Base!.Value.GetProperty("VocabQuizShowTextWithPhoto").GetBoolean());
    }

    [Fact]
    public async Task The_starter_skill_is_saved_for_its_owner_and_queued_as_a_row()
    {
        using var harness = new StudyDeviceHarness();
        await SeedAsync(harness, "LearnerLed");

        var id = await harness.Queries.SaveStarterSkillAsync(
            new SkillProfile { Title = "Korean Basics", Description = "Foundations", Language = "Korean" }, Owner,
            CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(id));
        Assert.Equal(["Korean Basics|Korean|" + Owner], await harness.QueryAsync(Owner,
            "SELECT \"Title\" || '|' || \"Language\" || '|' || \"UserProfileId\" FROM \"SkillProfile\" WHERE \"Id\" = @id",
            r => r.GetString(0), ("@id", id)));
        var queued = Assert.Single(await Outbox(harness));
        Assert.Equal((SyncChangeKinds.RowUpsert, "SkillProfile", id), (queued.Kind, queued.Table, queued.Row));
        var upsert = JsonSerializer.Deserialize<SyncRowUpsert>(queued.Data, Web)!;
        Assert.Equal("Korean Basics", upsert.Fields.GetProperty("Title").GetString());
        Assert.Equal(Owner, upsert.Fields.GetProperty("UserProfileId").GetString());
        Assert.Equal(string.Empty, await harness.Queries.SaveStarterSkillAsync(new SkillProfile(), "", CancellationToken.None));
    }

    private static DeviceQuizLearnerWrites Writes(StudyDeviceHarness harness) =>
        new(harness.Databases, null!,
            new SentenceStudio.Native.Device.Stores.DeviceUserProfileStore(harness.Databases,
                new DeviceTestDatabase.SignedInLearner { Owner = Owner },
                NullLogger<SentenceStudio.Native.Device.Stores.DeviceUserProfileStore>.Instance),
            NullLogger<DeviceQuizLearnerWrites>.Instance);

    private static async Task SeedAsync(StudyDeviceHarness harness, string mode)
    {
        var database = await harness.Databases.ForOwnerAsync(Owner, CancellationToken.None);
        await database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "UserProfile" ("Id", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt", "LearningMode")
                VALUES (@owner, 'English', 'Korean', 20, '2026-12-01 00:00:00.0000000', @mode)
                """, CancellationToken.None, ("@owner", Owner), ("@mode", mode));
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "UserProfileId", "TargetLanguageTerm")
                VALUES ('word', '2026-12-01 00:00:00.0000000', '2026-12-01 00:00:00.0000000', @owner, '사과'),
                       ('other', '2026-12-01 00:00:00.0000000', '2026-12-01 00:00:00.0000000', @other, '배')
                """, CancellationToken.None, ("@owner", Owner), ("@other", StudyDeviceHarness.OwnerB));
        }, CancellationToken.None);
    }

    private static Task<List<(string Kind, string? Table, string? Row, string Data)>> Outbox(StudyDeviceHarness harness) =>
        harness.QueryAsync(Owner, "SELECT \"Kind\", \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => (r.Str("Kind"), r.StrOrNull("TableName"), r.StrOrNull("RowId"), r.Str("Data")));
}
