using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Profile;

/// <summary>
/// The app-level profile calls the shared Razor pages make (<see cref="IUserProfileAppStore"/>),
/// answered by the device data layer on a real SQLite file for MAUI.
/// </summary>
public sealed class DeviceUserProfileAppStoreTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;

    private static IUserProfileAppStore Profiles(DeviceTestDatabase db) =>
        new DeviceUserProfileStore(db.Databases, db.Scope, NullLogger<DeviceUserProfileStore>.Instance);

    [Fact]
    public async Task The_active_profile_is_the_signed_in_learners_row_and_nobody_signed_in_has_none()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Profiles(db);

        Assert.Equal(A, (await store.GetAsync())!.Id);
        Assert.Equal(A, Assert.Single(await store.ListAsync()).Id);
        db.Scope.Owner = null;
        Assert.Null(await store.GetAsync());
        Assert.Empty(await store.ListAsync());
        Assert.Equal("Korean", (await store.GetOrCreateDefaultAsync()).TargetLanguage);
    }

    [Fact]
    public async Task A_whole_profile_save_sends_the_editable_fields_and_refuses_another_learners_profile()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Profiles(db);

        var profile = (await store.GetAsync())!;
        profile.Name = "Mina";
        Assert.Equal(1, await store.SaveAsync(profile));
        Assert.Equal("Mina", (await store.GetAsync())!.Name);
        Assert.Contains(await db.OutboxAsync(A), change => change.Kind == SyncChangeKinds.ProfileUpdate);

        Assert.Equal(-1, await store.SaveAsync(new UserProfile { Id = B, Name = "Other" }));
        Assert.Equal(-1, await store.DeleteAsync(profile));
        Assert.Equal("Mina", (await store.GetAsync())!.Name);
    }

    [Fact]
    public async Task The_quiz_photo_text_choice_is_saved_once_and_queued_with_its_old_value()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Profiles(db);
        var before = (await store.GetAsync())!.VocabQuizShowTextWithPhoto;

        Assert.True(await store.SaveVocabQuizShowTextWithPhotoAsync(A, !before));
        Assert.True(await store.SaveVocabQuizShowTextWithPhotoAsync(A, !before));
        Assert.Equal(!before, (await store.GetAsync())!.VocabQuizShowTextWithPhoto);
        Assert.Single(await db.OutboxAsync(A), change => change.Kind == SyncChangeKinds.ProfileUpdate);
        Assert.False(await store.SaveVocabQuizShowTextWithPhotoAsync(B, true));
    }
}
