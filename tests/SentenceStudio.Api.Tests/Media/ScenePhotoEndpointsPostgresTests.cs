using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Media;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Media;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Media;

/// <summary>
/// Scene photos on PostgreSQL with the change log: an upload stores the photo under the learner's
/// prefix and makes the row their other devices pull; a resend changes nothing; another learner
/// can neither take the ID, read the photo nor remove it; a removal (the API's or a device's
/// <c>sceneImage.delete</c>) takes the row and the photo. Skips without a scratch server
/// (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class ScenePhotoEndpointsPostgresTests
{
    internal static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 1, 2, 3];
    internal static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 0, 16, 74, 70, 73, 70];

    [ApplicationOperationPostgresFact]
    public async Task An_upload_makes_the_learners_row_once_and_their_pull_brings_it()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_upload");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var photos = new InMemoryScenePhotoStore();
        var id = Guid.NewGuid().ToString();
        var position = (await PullAllAsync(harness, a, 0)).Position;

        var first = await UploadAsync(harness, photos, a, id, Png);
        first.Status.Should().Be(StatusCodes.Status200OK);
        first.Url.Should().Be(ScenePhotos.Url(Guid.Parse(id), "png"));
        photos.Blobs.Keys.Should().Equal(AzureBlobScenePhotoStore.BlobName(a, $"{Guid.Parse(id):N}.png"));
        photos.Blobs.Values.Single().ContentType.Should().Be("image/png");

        // The answer was lost and the device sends it again: the same row, nothing more stored.
        var again = await UploadAsync(harness, photos, a, id, Png);
        again.Should().Be(first);
        await using (var db = harness.NewContext())
        {
            var row = await db.SceneImages.SingleAsync();
            (row.Id, row.UserProfileId, row.Url).Should().Be((id, a, first.Url));
        }

        var pulled = await PullAllAsync(harness, a, position);
        pulled.Rows.Should().ContainSingle(row => row.Table == "SceneImage" && row.Id == id)
            .Which.Row!.Value.GetProperty("Url").GetString().Should().Be(first.Url);
        (await PullAllAsync(harness, b, 0)).Rows.Should().NotContain(row => row.Table == "SceneImage");
    }

    [ApplicationOperationPostgresFact]
    public async Task Another_learner_cannot_take_read_or_remove_a_learners_photo()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_owners");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var photos = new InMemoryScenePhotoStore();
        var id = Guid.NewGuid().ToString();
        (await UploadAsync(harness, photos, a, id, Png)).Status.Should().Be(StatusCodes.Status200OK);

        (await UploadAsync(harness, photos, b, id, Jpeg)).Status.Should().Be(StatusCodes.Status409Conflict);
        photos.Blobs.Keys.Should().OnlyContain(name => name.Contains(Guid.Parse(a).ToString("N")));
        await using (var db = harness.NewContext())
            (await ScenePhotoEndpoints.ReadAsync(db, photos, b, id, CancellationToken.None)).Should().BeNull();
        await using (var db = harness.NewContext())
            (await ScenePhotoEndpoints.DeleteAsync(db, photos, b, id, NullLogger.Instance, CancellationToken.None))
                .Should().BeFalse();

        var refused = await PushAsync(harness, photos, b, new SyncSceneImageDelete(id));
        refused.Status.Should().Be(SyncPushStatus.Refused);
        await using (var db = harness.NewContext())
        {
            (await db.SceneImages.CountAsync()).Should().Be(1);
            (await ScenePhotoEndpoints.ReadAsync(db, photos, a, id, CancellationToken.None))!.Value.Content
                .Should().Equal(Png);
        }
        photos.Blobs.Should().ContainSingle();
    }

    [ApplicationOperationPostgresFact]
    public async Task Only_images_of_up_to_8_MB_with_a_row_id_are_kept()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_limits");
        var a = Guid.NewGuid().ToString();
        var photos = new InMemoryScenePhotoStore();

        (await UploadAsync(harness, photos, a, "not-a-guid", Png)).Status.Should().Be(StatusCodes.Status400BadRequest);
        (await UploadAsync(harness, photos, a, Guid.NewGuid().ToString(), "<svg/>"u8.ToArray()))
            .Status.Should().Be(StatusCodes.Status415UnsupportedMediaType);
        (await UploadAsync(harness, photos, a, Guid.NewGuid().ToString(), null))
            .Status.Should().Be(StatusCodes.Status413PayloadTooLarge);
        photos.Blobs.Should().BeEmpty();
        await using var db = harness.NewContext();
        (await db.SceneImages.CountAsync()).Should().Be(0);
    }

    [ApplicationOperationPostgresFact]
    public async Task Only_the_lowercase_dashed_form_of_an_id_is_a_photos_id_so_one_photo_has_one_row()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_idcase");
        var a = Guid.NewGuid().ToString();
        var photos = new InMemoryScenePhotoStore();
        var id = Guid.NewGuid();

        foreach (var other in new[] { id.ToString("D").ToUpperInvariant(), id.ToString("N"), id.ToString("B") })
            (await UploadAsync(harness, photos, a, other, Png)).Status.Should().Be(StatusCodes.Status400BadRequest);
        photos.Blobs.Should().BeEmpty();
        (await UploadAsync(harness, photos, a, id.ToString(), Png)).Status.Should().Be(StatusCodes.Status200OK);
        photos.Blobs.Should().ContainSingle();

        // A removal under another spelling names no row of the learner's and leaves the photo.
        await using (var db = harness.NewContext())
            (await ScenePhotoEndpoints.DeleteAsync(db, photos, a, id.ToString("D").ToUpperInvariant(),
                NullLogger.Instance, CancellationToken.None)).Should().BeTrue();
        (await PushAsync(harness, photos, a, new SyncSceneImageDelete(id.ToString("N"))))
            .Status.Should().Be(SyncPushStatus.Applied);
        photos.Blobs.Should().ContainSingle();
        await using (var db = harness.NewContext())
            (await db.SceneImages.Select(image => image.Id).ToListAsync()).Should().Equal(id.ToString());

        (await PushAsync(harness, photos, a, new SyncSceneImageDelete(id.ToString())))
            .Status.Should().Be(SyncPushStatus.Applied);
        photos.Blobs.Should().BeEmpty();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_link_image_under_the_same_id_is_not_turned_into_a_photo()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_link");
        var a = Guid.NewGuid().ToString();
        var id = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.SceneImages.Add(new SceneImage { Id = id, Url = "https://example.test/park.jpg", UserProfileId = a });
            await db.SaveChangesAsync();
        }
        var photos = new InMemoryScenePhotoStore();

        (await UploadAsync(harness, photos, a, id, Png)).Status.Should().Be(StatusCodes.Status409Conflict);
        photos.Blobs.Should().BeEmpty();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_removal_by_the_api_or_a_device_takes_the_row_and_the_photo_and_devices_pull_it_as_removed()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_remove");
        var a = Guid.NewGuid().ToString();
        var photos = new InMemoryScenePhotoStore();
        var (web, device) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await UploadAsync(harness, photos, a, web, Png);
        await UploadAsync(harness, photos, a, device, Jpeg);
        var position = (await PullAllAsync(harness, a, 0)).Position;

        await using (var db = harness.NewContext())
            (await ScenePhotoEndpoints.DeleteAsync(db, photos, a, web, NullLogger.Instance, CancellationToken.None))
                .Should().BeTrue();
        var change = new SyncSceneImageDelete(device);
        (await PushAsync(harness, photos, a, change, "remove-1")).Status.Should().Be(SyncPushStatus.Applied);
        // A resend is a duplicate, and an already removed row is done.
        (await PushAsync(harness, photos, a, change, "remove-1")).Status.Should().Be(SyncPushStatus.Duplicate);
        (await PushAsync(harness, photos, a, change, "remove-2")).Status.Should().Be(SyncPushStatus.Applied);

        photos.Blobs.Should().BeEmpty();
        await using (var db = harness.NewContext())
            (await db.SceneImages.CountAsync()).Should().Be(0);
        var pulled = await PullAllAsync(harness, a, position);
        pulled.Rows.Where(row => row.Table == "SceneImage").Select(row => (row.Id, row.Row is null))
            .Should().BeEquivalentTo([(web, true), (device, true)]);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_photo_removed_on_another_device_is_not_made_again_by_a_late_resend()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("scenephoto_resend");
        var a = Guid.NewGuid().ToString();
        var photos = new InMemoryScenePhotoStore();
        var id = Guid.NewGuid().ToString();
        await UploadAsync(harness, photos, a, id, Png);
        (await PushAsync(harness, photos, a, new SyncSceneImageDelete(id))).Status.Should().Be(SyncPushStatus.Applied);

        (await UploadAsync(harness, photos, a, id, Png)).Status.Should().Be(StatusCodes.Status410Gone);

        photos.Blobs.Should().BeEmpty();
        await using var db = harness.NewContext();
        (await db.SceneImages.CountAsync()).Should().Be(0);
    }

    private static async Task<ScenePhotoEndpoints.UploadResult> UploadAsync(ApplicationOperationPostgresHarness harness,
        InMemoryScenePhotoStore photos, string owner, string id, byte[]? body)
    {
        await using var db = harness.NewContext();
        return await ScenePhotoEndpoints.UploadAsync(db, photos, owner, id, body, NullLogger.Instance,
            CancellationToken.None);
    }

    private static async Task<SyncPushResult> PushAsync(ApplicationOperationPostgresHarness harness,
        InMemoryScenePhotoStore photos, string owner, SyncSceneImageDelete delete, string? changeId = null)
    {
        await using var db = harness.NewContext();
        var change = new SyncPushedChange(changeId ?? Guid.NewGuid().ToString(), SyncChangeKinds.SceneImageDelete,
            JsonSerializer.SerializeToElement(delete, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            DateTime.UtcNow);
        var answer = await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A, [change]),
            NullLogger.Instance, CancellationToken.None, photos: photos);
        return answer.Results.Single();
    }

    private static async Task<SyncPullResponse> PullAllAsync(ApplicationOperationPostgresHarness harness, string owner,
        long position)
    {
        var rows = new List<SyncPulledRow>();
        string? cursor = null;
        while (true)
        {
            await using var db = harness.NewContext();
            var page = await DeviceSyncEndpoints.PullAsync(db, owner, new SyncPullRequest(position, cursor),
                CancellationToken.None);
            rows.AddRange(page.Rows);
            if (!page.More)
                return page with { Rows = rows };
            cursor = page.Cursor;
            position = page.Position;
        }
    }
}
