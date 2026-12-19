using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Profile;

/// <summary>
/// The profile and skill writes of the device build on real SQLite files: what each stores, the
/// change it queues, and that another learner's rows and an absent owner are never touched.
/// </summary>
public sealed class DeviceProfileWritesTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static DeviceUserProfileStore Profiles(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceUserProfileStore>.Instance);

    private static DeviceSkillProfileStore Skills(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceSkillProfileStore>.Instance);

    private static async Task<SyncFieldsUpdate> OnlyProfileUpdate(DeviceTestDatabase db, string owner)
    {
        var queued = Assert.Single(await db.OutboxAsync(owner), c => c.Kind == SyncChangeKinds.ProfileUpdate);
        Assert.Equal(("UserProfile", owner), (queued.Table, queued.Row));
        return JsonSerializer.Deserialize<SyncFieldsUpdate>(queued.Data, Web)!;
    }

    [Fact]
    public async Task An_edit_of_the_profile_stores_the_fields_and_queues_each_with_its_old_value()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        await db.SeedLearnerAsync(B);

        var result = await Profiles(db).SaveEditableProfileForOwnerAsync(
            A, "Mina", "English", "Japanese", displayLanguage: "Korean", preferredSessionMinutes: 45, targetCefrLevel: null);

        Assert.Equal(1, result);
        var row = await Profiles(db).GetByIdAsync(A);
        Assert.Equal(("Mina", "Japanese", "Korean", 45), (row!.Name, row.TargetLanguage, row.DisplayLanguage, row.PreferredSessionMinutes));
        var update = await OnlyProfileUpdate(db, A);
        Assert.Equal("Mina", update.Fields.GetProperty("Name").GetString());
        Assert.Equal("Japanese", update.Fields.GetProperty("TargetLanguage").GetString());
        Assert.Equal(45, update.Fields.GetProperty("PreferredSessionMinutes").GetInt32());
        Assert.Equal("Korean", update.Base!.Value.GetProperty("TargetLanguage").GetString());
        Assert.False(update.Fields.TryGetProperty("NativeLanguage", out _)); // unchanged: not sent
        // The other learner's profile and queue are untouched; while A is signed in B's is not read at all.
        Assert.Null(await Profiles(db).GetByIdAsync(B));
        db.Scope.Owner = B;
        Assert.Equal("Learner", (await Profiles(db).GetByIdAsync(B))!.Name);
        Assert.Empty(await db.OutboxAsync(B));
    }

    [Fact]
    public async Task A_repeat_edit_writes_and_queues_nothing_and_a_missing_profile_or_owner_is_refused()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Profiles(db);

        Assert.Equal(0, await store.SaveEditableProfileForOwnerAsync(
            A, "Learner", "English", "Korean", null, null, null));
        Assert.Empty(await db.OutboxAsync(A));
        // Another learner than the signed-in one is refused; the signed-in learner with no profile row is missing.
        Assert.Equal(-1, await store.SaveEditableProfileForOwnerAsync(
            B, "Learner", "English", "Korean", null, null, null));
        db.Scope.Owner = B;
        Assert.Equal(IUserProfileWriteStore.EditableProfileSaveMissing, await store.SaveEditableProfileForOwnerAsync(
            B, "Learner", "English", "Korean", null, null, null));
        db.Scope.Owner = A;
        Assert.Equal(-1, await store.SaveEditableProfileForOwnerAsync(
            "", "Learner", "English", "Korean", null, null, null));
        Assert.Equal(-1, await store.SaveEditableProfileForOwnerAsync(
            A, " ", "English", "Korean", null, null, null));
        Assert.Equal(-1, await store.SaveEditableProfileForOwnerAsync(
            A, "Learner", "English", "Korean", null, 0, null));
        Assert.Empty(await db.OutboxAsync(A));
        Assert.Empty(await db.OutboxAsync(B));
    }

    [Fact]
    public async Task Onboarding_makes_the_row_when_absent_and_the_first_level_setting_with_its_change()
    {
        using var db = new DeviceTestDatabase();
        var store = Profiles(db);

        var created = await store.SaveOnboardingProfileForOwnerAsync(
            A, "Mina", "English", "Korean", 30, "a2", "mina@example.test");
        var repeated = await store.SaveOnboardingProfileForOwnerAsync(
            A, "Mina", "English", "Korean", 30, "a2", "mina@example.test");

        Assert.Equal(1, created);
        Assert.Equal(0, repeated);
        var row = (await store.GetByIdAsync(A))!;
        Assert.Equal(("Mina", "mina@example.test", "English", "a2", 30), (row.Name, row.Email, row.DisplayLanguage, row.TargetCEFRLevel, row.PreferredSessionMinutes));
        var levels = await db.QueryAsync(A,
            "SELECT \"Language\", \"Value\" FROM \"LearnerSetting\" WHERE \"Name\" = 'level.current'",
            r => (r.Str("Language"), r.Str("Value")));
        var level = Assert.Single(levels);
        Assert.Equal(("Korean", "cefr:A2"), level);
        var outbox = await db.OutboxAsync(A);
        Assert.Single(outbox, c => c.Kind == SyncChangeKinds.ProfileUpdate);
        Assert.Single(outbox, c => c.Kind == SyncChangeKinds.RowUpsert && c.Table == "LearnerSetting");
        Assert.Equal(-1, await store.SaveOnboardingProfileForOwnerAsync(
            A, "Mina", "English", "Korean", 0, "A2", null));
    }

    [Fact]
    public async Task A_learner_who_has_a_level_keeps_it_through_a_profile_save()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        await db.ExecAsync(A, "UPDATE \"UserProfile\" SET \"TargetCEFRLevel\" = 'B1'");
        var id = SentenceStudio.Services.SyncIds.LearnerSetting(A, "Korean", "level.current");
        await db.ExecAsync(A,
            "INSERT INTO \"LearnerSetting\" (\"Id\", \"UserProfileId\", \"Language\", \"Name\", \"Value\", \"UpdatedAt\") VALUES (@id, @a, 'Korean', 'level.current', 'C1', @t)",
            ("@id", id), ("@a", A), ("@t", DateTime.UtcNow));

        await Profiles(db).SaveEditableProfileForOwnerAsync(A, "New", "English", "Korean", null, null, null);

        var values = await db.QueryAsync(A, "SELECT \"Value\" FROM \"LearnerSetting\"", r => r.Str("Value"));
        Assert.Equal(["C1"], values);
        Assert.DoesNotContain(await db.OutboxAsync(A), c => c.Table == "LearnerSetting");
    }

    [Fact]
    public async Task Session_length_learning_mode_and_app_language_are_single_field_updates()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        await db.SeedLearnerAsync(B);
        var store = Profiles(db);

        Assert.True(await store.SavePreferredSessionMinutesAsync(A, 40));
        Assert.True(await store.SavePreferredSessionMinutesAsync(A, 40)); // already stored: true, no second change
        Assert.True(await store.SaveLearningModeAsync(A, LearningMode.PracticeLed));
        Assert.True(await store.SaveDisplayLanguageAsync(A, "Korean"));
        Assert.False(await store.SaveDisplayLanguageAsync(A, "Klingon"));
        Assert.False(await store.SavePreferredSessionMinutesAsync("", 40));
        Assert.False(await store.SaveLearningModeAsync(A, (LearningMode)99));
        Assert.False(await store.SaveLearningModeAsync("33333333-3333-4333-8333-333333333333", LearningMode.PracticeLed));

        var row = (await store.GetByIdAsync(A))!;
        Assert.Equal((40, LearningMode.PracticeLed, "Korean"), (row.PreferredSessionMinutes, row.LearningMode, row.DisplayLanguage));
        var updates = (await db.OutboxAsync(A)).Where(c => c.Kind == SyncChangeKinds.ProfileUpdate)
            .Select(c => JsonSerializer.Deserialize<SyncFieldsUpdate>(c.Data, Web)!).ToList();
        Assert.Equal(3, updates.Count);
        Assert.Equal("PracticeLed", updates[1].Fields.GetProperty("LearningMode").GetString());
        Assert.Equal("LearnerLed", updates[1].Base!.Value.GetProperty("LearningMode").GetString());
        Assert.Equal(20, updates[0].Base!.Value.GetProperty("PreferredSessionMinutes").GetInt32());
        Assert.False(await store.SaveLearningModeAsync(B, LearningMode.PracticeLed)); // not the signed-in learner
        db.Scope.Owner = B;
        Assert.Equal(LearningMode.LearnerLed, (await store.GetByIdAsync(B))!.LearningMode);
        Assert.Empty(await db.OutboxAsync(B));
    }

    [Fact]
    public async Task A_skill_is_saved_edited_archived_and_deleted_with_a_change_for_each()
    {
        using var db = new DeviceTestDatabase();
        var skills = Skills(db);

        var id = await skills.SaveAsync(new SkillProfile { Title = "Cafe", Description = "Order", Language = "Korean" });
        var item = (await skills.GetAsync(id, includeArchived: true))!;
        Assert.Equal((A, "Cafe"), (item.UserProfileId, item.Title));
        item.Title = "Cafe talk";
        Assert.Equal(id, await skills.SaveAsync(item));
        Assert.Equal(1, await skills.SetArchivedAsync(id, true));
        Assert.Equal(0, await skills.SetArchivedAsync(id, true)); // already so
        Assert.Empty(await skills.ListAsync());
        Assert.Single(await skills.ListAsync(includeArchived: true));
        Assert.Equal(1, await skills.DeleteAsync(item));
        Assert.Empty(await skills.ListAsync(includeArchived: true));

        var kinds = (await db.OutboxAsync(A)).Select(c => c.Kind).ToList();
        Assert.Equal(
            [SyncChangeKinds.RowUpsert, SyncChangeKinds.RowUpsert, SyncChangeKinds.RowUpsert, SyncChangeKinds.RowDelete],
            kinds);
        var all = (await db.OutboxAsync(A)).Select(c => JsonDocument.Parse(c.Data).RootElement.Clone()).ToList();
        Assert.Equal("Cafe", all[0].GetProperty("fields").GetProperty("Title").GetString());
        Assert.Equal("Cafe talk", all[1].GetProperty("fields").GetProperty("Title").GetString());
        Assert.False(all[1].GetProperty("fields").TryGetProperty("Description", out _)); // only the change
        Assert.True(all[2].GetProperty("fields").GetProperty("IsArchived").GetBoolean());
    }

    [Fact]
    public async Task Another_learners_skill_and_an_absent_owner_are_refused()
    {
        using var db = new DeviceTestDatabase();
        var skills = Skills(db);
        await db.ExecAsync(A,
            "INSERT INTO \"SkillProfile\" (\"Id\", \"Language\", \"UserProfileId\", \"CreatedAt\", \"UpdatedAt\") VALUES ('theirs', 'Korean', @b, @t, @t)",
            ("@b", B), ("@t", DateTime.UtcNow));

        Assert.Equal(string.Empty, await skills.SaveAsync(new SkillProfile { Id = "theirs", Title = "Mine now" }));
        Assert.Equal(0, await skills.SetArchivedAsync("theirs", true));
        Assert.Equal(0, await skills.DeleteAsync(new SkillProfile { Id = "theirs" }));
        Assert.Equal(string.Empty, await skills.SaveAsync(new SkillProfile { Title = "Other" }, userProfileId: "not-a-guid"));
        db.Scope.Owner = null;
        Assert.Equal(string.Empty, await skills.SaveAsync(new SkillProfile { Title = "Nobody's" }));
        Assert.Empty(await skills.ListAsync());
        Assert.Null(await skills.GetAsync("theirs"));

        Assert.Empty(await db.OutboxAsync(A));
        Assert.Equal(B, (await db.QueryAsync(A, "SELECT \"UserProfileId\" FROM \"SkillProfile\"", r => r.Str("UserProfileId"))).Single());
        Assert.Equal("", (await db.QueryAsync(A, "SELECT COALESCE(\"Title\", '') AS T FROM \"SkillProfile\"", r => r.Str("T"))).Single());
    }
}
