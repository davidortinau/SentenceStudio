using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Media;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>
/// Scene photos on a real device database and folder, against a stand-in for the API's photo
/// routes: a photo taken here is uploaded and its row takes the stored URL, a refusal or an outage
/// leaves it queued, a removal of a stored photo is queued for the server, a stored photo is
/// downloaded once and then read offline, and one learner's photos never reach another's folder.
/// </summary>
public sealed class DeviceScenePhotosTests : IDisposable
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 0, 16, 74, 70, 73, 70];

    private readonly DeviceTestDatabase _db = new();
    private readonly string _photoRoot = Path.Combine(Path.GetTempPath(), "sentencestudio-scene-photo-tests",
        Guid.NewGuid().ToString("N"));
    private readonly FakePhotoApi _api = new();
    private readonly DeviceScenePhotos _photos;
    private readonly HttpClient _http;

    public DeviceScenePhotosTests()
    {
        _photos = new DeviceScenePhotos(_photoRoot, NullLogger<DeviceScenePhotos>.Instance);
        _http = new HttpClient(_api) { BaseAddress = new Uri("http://api.invalid/") };
    }

    private Task<string?> Token(CancellationToken _) => Task.FromResult<string?>(Owner);

    private async Task<(string Id, string Path)> TakePhotoAsync(string owner = Owner)
    {
        var id = Guid.NewGuid();
        var name = ScenePhotos.FileName(id, "jpg");
        var folder = _photos.OwnerFolder(owner)!;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        await File.WriteAllBytesAsync(path, Jpeg);
        var rows = new DeviceSceneImageRows(_db.Databases, _db.Scope, NullLogger<DeviceSceneImageRows>.Instance,
            new Pending(), _photos);
        await rows.AddAsync(owner, new SceneImage { Id = id.ToString(), Url = DeviceScenePhotos.LocalScheme + name }, default);
        return (id.ToString(), path);
    }

    private async Task<string?> UrlAsync(string id, string owner = Owner) =>
        (await _db.QueryAsync(owner, "SELECT \"Url\" FROM \"SceneImage\" WHERE \"Id\" = @id", r => r.GetString(0),
            ("@id", id))).SingleOrDefault();

    [Fact]
    public async Task A_photo_taken_here_is_uploaded_once_and_its_row_takes_the_stored_url()
    {
        await _db.SeedLearnerAsync(Owner);
        var (id, path) = await TakePhotoAsync();

        var database = await _db.Databases.ForOwnerAsync(Owner, default);
        Assert.Equal(1, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));

        var stored = ScenePhotos.Url(Guid.Parse(id), "jpg");
        Assert.Equal(stored, await UrlAsync(id));
        Assert.Equal(Jpeg, _api.Stored[id]);
        Assert.Equal(1, _api.Puts);
        Assert.Equal($"Bearer {Owner}", _api.LastAuthorization);
        // The file is kept under the same name as the offline copy.
        Assert.True(File.Exists(path));
        Assert.Equal(path, _photos.FilePath(Owner, stored));
        Assert.Empty(await _db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task An_outage_leaves_the_photo_queued_and_a_refusal_keeps_it_on_the_device()
    {
        await _db.SeedLearnerAsync(Owner);
        var (id, _) = await TakePhotoAsync();
        var database = await _db.Databases.ForOwnerAsync(Owner, default);

        _api.Answer = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        Assert.StartsWith(DeviceScenePhotos.LocalScheme, await UrlAsync(id));

        _api.Answer = HttpStatusCode.Conflict;
        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        Assert.Equal(2, _api.Puts);
        Assert.StartsWith(DeviceScenePhotos.LocalScheme, await UrlAsync(id));

        _api.Fail = true;
        var other = await TakePhotoAsync();
        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        _api.Fail = false;
        _api.Answer = HttpStatusCode.OK;
        Assert.Equal(1, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));
        Assert.StartsWith(ScenePhotos.Scheme, await UrlAsync(other.Id));
    }

    [Fact]
    public async Task A_photo_removed_while_it_was_on_its_way_is_removed_on_the_server_too()
    {
        await _db.SeedLearnerAsync(Owner);
        var (id, path) = await TakePhotoAsync();
        var database = await _db.Databases.ForOwnerAsync(Owner, default);
        _api.OnPut = () => _db.ExecAsync(Owner, "DELETE FROM \"SceneImage\" WHERE \"Id\" = @id", ("@id", id))
            .GetAwaiter().GetResult();

        Assert.Equal(1, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));

        var queued = Assert.Single(await _db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.SceneImageDelete, "SceneImage", id), (queued.Kind, queued.Table, queued.Row));
        Assert.Equal(id, JsonSerializer.Deserialize<SyncSceneImageDelete>(queued.Data,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Id);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_photo_the_server_says_was_removed_elsewhere_goes_here_too()
    {
        await _db.SeedLearnerAsync(Owner);
        var (id, path) = await TakePhotoAsync();
        var database = await _db.Databases.ForOwnerAsync(Owner, default);
        _api.Answer = HttpStatusCode.Gone;

        Assert.Equal(0, await _photos.UploadPendingAsync(database, _http, Token, Owner, default));

        Assert.Null(await UrlAsync(id));
        Assert.False(File.Exists(path));
        Assert.Empty(await _db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task Removing_a_stored_photo_queues_its_removal_and_a_photo_not_uploaded_yet_queues_nothing()
    {
        await _db.SeedLearnerAsync(Owner);
        ISceneImageStore store = new DeviceSceneImageRows(_db.Databases, _db.Scope,
            NullLogger<DeviceSceneImageRows>.Instance, new Pending(), _photos);
        var (local, localPath) = await TakePhotoAsync();
        var (uploaded, uploadedPath) = await TakePhotoAsync();
        var storedUrl = ScenePhotos.Url(Guid.Parse(uploaded), "jpg");
        await _db.ExecAsync(Owner, "UPDATE \"SceneImage\" SET \"Url\" = @url WHERE \"Id\" = @id",
            ("@url", storedUrl), ("@id", uploaded));
        var link = new SceneImage { Url = "https://example.test/park.jpg" };
        await store.SaveAsync(link);

        Assert.Equal(1, await store.DeleteAsync(new SceneImage { Id = local }));
        Assert.Equal(1, await store.DeleteAsync(new SceneImage { Id = uploaded }));
        Assert.Equal(1, await store.DeleteAsync(link));

        var queued = await _db.OutboxAsync(Owner);
        Assert.Equal([uploaded, link.Id], queued.Select(change => change.Row));
        Assert.All(queued, change => Assert.Equal(SyncChangeKinds.SceneImageDelete, change.Kind));
        Assert.False(File.Exists(localPath));
        Assert.False(File.Exists(uploadedPath));
    }

    [Fact]
    public async Task A_stored_photo_is_downloaded_once_then_read_offline()
    {
        var id = Guid.NewGuid().ToString();
        var url = ScenePhotos.Url(Guid.Parse(id), "jpg");
        _api.Stored[id] = Jpeg;

        Assert.Equal(Jpeg, await _photos.LoadAsync(_http, Token, Owner, id, url, default));
        _api.Fail = true;
        Assert.Equal(Jpeg, await _photos.LoadAsync(_http, Token, Owner, id, url, default));
        Assert.Equal(1, _api.Gets);
        Assert.True(File.Exists(Path.Combine(_photos.OwnerFolder(Owner)!, ScenePhotos.FileNameOf(url)!)));

        // Offline with no copy: nothing, and no error.
        var missing = Guid.NewGuid().ToString();
        Assert.Null(await _photos.LoadAsync(_http, Token, Owner, missing,
            ScenePhotos.Url(Guid.Parse(missing), "png"), default));
    }

    [Fact]
    public async Task One_learners_photos_are_never_read_or_uploaded_for_another()
    {
        await _db.SeedLearnerAsync(Owner);
        var id = Guid.NewGuid().ToString();
        var url = ScenePhotos.Url(Guid.Parse(id), "jpg");
        _api.Stored[id] = Jpeg;
        Assert.NotNull(await _photos.LoadAsync(_http, Token, Owner, id, url, default));
        await TakePhotoAsync(Owner);

        Assert.NotEqual(_photos.FilePath(Owner, url), _photos.FilePath(Other, url));
        _api.Fail = true;
        Assert.Null(await _photos.LoadAsync(_http, _ => Task.FromResult<string?>(Other), Other, id, url, default));
        _api.Fail = false;
        var otherDatabase = await _db.Databases.ForOwnerAsync(Other, default);
        Assert.Equal(0, await _photos.UploadPendingAsync(otherDatabase, _http, _ => Task.FromResult<string?>(Other),
            Other, default));
        Assert.Equal(0, _api.Puts);
        // A URL cannot name a file outside the learner's folder.
        Assert.Null(_photos.FilePath(Owner, DeviceScenePhotos.LocalScheme + "../" + ScenePhotos.FileName(Guid.NewGuid(), "jpg")));
        Assert.Null(_photos.FilePath(Owner, ScenePhotos.Scheme + "../x.jpg"));
        Assert.Null(_photos.FilePath("not-a-learner", url));
    }

    public void Dispose()
    {
        _http.Dispose();
        _db.Dispose();
        if (Directory.Exists(_photoRoot))
            Directory.Delete(_photoRoot, recursive: true);
    }

    private sealed class Pending : IDevicePendingWrites
    {
        public List<string> Marked { get; } = [];
        public void MarkPending(string owner) => Marked.Add(owner);
    }

    /// <summary>The API's photo routes: PUT answers the stored URL, GET the stored bytes.</summary>
    private sealed class FakePhotoApi : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Stored { get; } = new(StringComparer.Ordinal);
        public HttpStatusCode Answer { get; set; } = HttpStatusCode.OK;
        public bool Fail { get; set; }
        public int Puts { get; private set; }
        public int Gets { get; private set; }
        public string? LastAuthorization { get; private set; }
        public Action? OnPut { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("offline");
            LastAuthorization = request.Headers.Authorization?.ToString();
            var id = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath.Split('/')[^1]);
            if (request.Method == HttpMethod.Get)
            {
                Gets++;
                return Stored.TryGetValue(id, out var bytes)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            Puts++;
            if (Answer != HttpStatusCode.OK)
                return new HttpResponseMessage(Answer);
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            Stored[id] = body;
            OnPut?.Invoke();
            var url = ScenePhotos.Url(Guid.Parse(id), ScenePhotos.DetectExtension(body)!);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new ScenePhotoUploaded(id, url),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json"),
            };
        }
    }
}
