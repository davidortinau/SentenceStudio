using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Media;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Describe a Scene photos across two devices of one learner and a device of another, through the
/// API's own photo and sync code on the scratch database (docs/sync-contract.md, "Scene photos"):
/// a photo taken offline goes up when the device is back, the other device pulls its row and
/// downloads it once, a removal on either device takes the row, the stored photo and the other
/// device's copy, and the other learner never sees any of it.
/// </summary>
public sealed class ScenePhotoSimulationTests(SyncSimulationTests.Server server)
    : IClassFixture<SyncSimulationTests.Server>
{
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 0, 16, 74, 70, 73, 70, 0, 1];

    [SimulationFact]
    public async Task A_photo_taken_offline_reaches_the_learners_other_device_and_its_removal_reaches_both()
    {
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await server.SeedLearnerAsync(a, 3);
        await server.SeedLearnerAsync(b, 3);
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation-photos", Guid.NewGuid().ToString("N"));
        using var phone = server.Device("phone", a, folder);
        using var tablet = server.Device("tablet", a, folder);
        using var other = server.Device("other", b, folder);
        try
        {
            foreach (var device in new[] { phone, tablet, other })
                await device.SyncAsync();

            // Taken offline: the row waits on the phone with its file.
            phone.Online = false;
            var id = await TakePhotoAsync(phone);
            Assert.Null(await phone.SyncAsync());
            Assert.StartsWith(DeviceScenePhotos.LocalScheme, await UrlAsync(phone, id));

            phone.Online = true;
            await phone.SyncAsync();
            var stored = ScenePhotos.Url(Guid.Parse(id), "jpg");
            Assert.Equal(stored, await UrlAsync(phone, id));
            Assert.Equal(Jpeg, Assert.Single(server.Photos.Blobs).Value.Content);

            // The tablet pulls the row and downloads the photo once; then it is read offline.
            await tablet.SyncAsync();
            Assert.Equal(stored, await UrlAsync(tablet, id));
            Assert.Equal(Jpeg, await tablet.LoadScenePhotoAsync(id, stored));
            var copy = tablet.ScenePhotos.FilePath(a, stored)!;
            Assert.True(File.Exists(copy));
            var blobs = server.Photos.Blobs.ToDictionary();
            server.Photos.Blobs.Clear();
            Assert.Equal(Jpeg, await tablet.LoadScenePhotoAsync(id, stored));
            foreach (var (name, blob) in blobs)
                server.Photos.Blobs[name] = blob;

            // The other learner pulls no row and cannot fetch the photo.
            await other.SyncAsync();
            Assert.Empty(await other.QueryAsync("SELECT \"Id\" FROM \"SceneImage\"", r => r.GetString(0)));
            Assert.Null(await other.LoadScenePhotoAsync(id, stored));

            // Removed on the tablet: the server's row and photo go, and the phone's row and file.
            var rows = Rows(tablet);
            Assert.Single(await rows.DeleteAsync(a, [id], () => true, default));
            tablet.ScenePhotos.DeleteFile(a, stored);
            await tablet.SyncAsync();
            Assert.Empty(server.Photos.Blobs);
            await phone.SyncAsync();
            Assert.Null(await UrlAsync(phone, id));
            Assert.False(File.Exists(phone.ScenePhotos.FilePath(a, stored)));
            Assert.False(File.Exists(copy));
            Assert.Equal(0, await phone.PendingAsync());
            Assert.Equal(0, await tablet.PendingAsync());
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private static DeviceSceneImageRows Rows(SimulatedDevice device) =>
        new(device.Databases, new SignedIn(device.Owner), NullLogger<DeviceSceneImageRows>.Instance,
            photos: device.ScenePhotos);

    /// <summary>What the native Scene page does with a picked photo: a file named by the row, and the row.</summary>
    private static async Task<string> TakePhotoAsync(SimulatedDevice device)
    {
        var id = Guid.NewGuid();
        var name = ScenePhotos.FileName(id, "jpg");
        var folder = device.ScenePhotos.OwnerFolder(device.Owner)!;
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, name), Jpeg);
        await Rows(device).AddAsync(device.Owner,
            new SceneImage { Id = id.ToString(), Url = DeviceScenePhotos.LocalScheme + name }, default);
        return id.ToString();
    }

    private static async Task<string?> UrlAsync(SimulatedDevice device, string id) =>
        (await device.QueryAsync("SELECT \"Url\" FROM \"SceneImage\" WHERE \"Id\" = @id", r => r.GetString(0),
            ("@id", id))).SingleOrDefault();

    private sealed class SignedIn(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}
