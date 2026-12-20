using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>The shared Scene page's images on a real device database: the learner's own and unowned
/// images; an added link stays on this device, a removal is queued for the server; another learner's
/// never touched.</summary>
public sealed class DeviceSceneImageStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    [Fact]
    public async Task An_image_is_added_edited_listed_and_removed_on_the_device_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        ISceneImageStore store = new DeviceSceneImageRows(db.Databases, db.Scope, NullLogger<DeviceSceneImageRows>.Instance);

        var image = new SceneImage { Url = "https://example.test/a.jpg" };
        Assert.Equal(1, await store.SaveAsync(image));
        Assert.Equal(Owner, image.UserProfileId);
        image.Description = "A park";
        Assert.Equal(1, await store.SaveAsync(image));
        Assert.Equal("A park", Assert.Single(await store.ListAsync()).Description);
        Assert.Equal(image.Id, (await store.GetRandomAsync())!.Id);

        await db.ExecAsync(Owner,
            "INSERT INTO \"SceneImage\" (\"Id\", \"Url\", \"IsSelected\", \"UserProfileId\") VALUES ('theirs', 'u', 0, @other)",
            ("@other", DeviceTestDatabase.OwnerB));
        Assert.Equal(-1, await store.SaveAsync(new SceneImage { Id = "theirs", Url = "mine now" }));
        Assert.Equal(0, await store.DeleteAsync(new SceneImage { Id = "theirs" }));

        Assert.Equal(1, await store.DeleteAsync(image));
        Assert.Empty(await store.ListAsync());
        // The removal goes to the server, which may hold the image (the web's, or another device's).
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SentenceStudio.Contracts.Sync.SyncChangeKinds.SceneImageDelete, image.Id), (queued.Kind, queued.Row));
    }

    [Fact]
    public async Task With_no_signed_in_learner_nothing_is_read_or_written()
    {
        using var db = new DeviceTestDatabase(signedIn: null);
        ISceneImageStore store = new DeviceSceneImageRows(db.Databases, db.Scope, NullLogger<DeviceSceneImageRows>.Instance);

        Assert.Empty(await store.ListAsync());
        Assert.Null(await store.GetRandomAsync());
        Assert.Equal(-1, await store.SaveAsync(new SceneImage { Url = "x" }));
    }
}
