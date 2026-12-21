using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Media;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.DeviceData.Media;

/// <summary>
/// Describe a Scene photos on the device (docs/sync-contract.md, "Scene photos"). A photo taken
/// here is a file under <c>{root}/{owner:N}/</c> and a row whose URL starts with
/// <see cref="LocalScheme"/>; each sync uploads such photos before it pushes, and the server makes
/// the row anew with a <see cref="ScenePhotos.Scheme"/> URL. A stored photo another device took is
/// downloaded on first use into the same folder under the name its URL gives, so it shows offline
/// afterwards. An upload that fails stays queued as the row it is, and goes with the next sync.
/// </summary>
public sealed partial class DeviceScenePhotos(string root, ILogger<DeviceScenePhotos> logger)
{
    /// <summary>The folder under the app's data folder that holds the photos (the native heads' choice).</summary>
    public const string FolderName = "SceneImages";

    /// <summary>A photo kept only on this device until it is uploaded (SceneImage.DevicePhotoScheme).</summary>
    public const string LocalScheme = "native-scene-image:";

    // Rows the server refused for good this run (the ID taken, a file it will not keep): not sent
    // again until the app starts again, so a refusal does not cost an upload on every sync.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _refused =
        new(StringComparer.Ordinal);

    public string Root { get; } = root;

    /// <summary>The owner's photo folder; owner IDs are GUIDs, anything else has none.</summary>
    public string? OwnerFolder(string owner) =>
        Guid.TryParse(owner, out var id) ? Path.Combine(Root, id.ToString("N")) : null;

    /// <summary>
    /// The file a row's URL names in the owner's folder: a photo not uploaded yet, or a stored
    /// photo's cached copy. Null for any other URL, so no URL reaches outside the folder.
    /// </summary>
    public string? FilePath(string owner, string? url)
    {
        if (OwnerFolder(owner) is not { } folder)
            return null;
        if (url is not null && url.StartsWith(LocalScheme, StringComparison.Ordinal))
        {
            var name = url[LocalScheme.Length..];
            return LocalName().IsMatch(name) ? Path.Combine(folder, name) : null;
        }
        return ScenePhotos.FileNameOf(url) is { } stored ? Path.Combine(folder, stored) : null;
    }

    /// <summary>
    /// A stored photo's bytes: the cached copy, else downloaded with <paramref name="token"/> and
    /// cached. Null when it cannot be had now (offline, signed out, no longer the learner's).
    /// </summary>
    public async Task<byte[]?> LoadAsync(HttpClient http, Func<CancellationToken, Task<string?>> token,
        string owner, string id, string url, CancellationToken cancellationToken)
    {
        if (FilePath(owner, url) is not { } path || !ScenePhotos.IsStored(url))
            return null;
        if (await ReadValidAsync(path, cancellationToken).ConfigureAwait(false) is { } cached)
            return cached;

        byte[] bytes;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ScenePhotos.Path(id));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                await token(cancellationToken).ConfigureAwait(false)
                    ?? throw new UnauthorizedAccessException("A photo download needs a signed-in owner."));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Scene photo download answered {Status}.", (int)response.StatusCode);
                return null;
            }
            if (response.Content.Headers.ContentLength > ScenePhotos.MaxBytes)
                return null;
            bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or UnauthorizedAccessException
            or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Scene photo download did not run: {Failure}.", ex.GetType().Name);
            return null;
        }
        if (bytes.Length is 0 or > ScenePhotos.MaxBytes || ScenePhotos.DetectExtension(bytes) is null)
            return null;
        try
        {
            await WriteAtomicAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Shown now all the same; the next view downloads it again.
            logger.LogWarning(ex, "A downloaded scene photo could not be kept on the device.");
        }
        return bytes;
    }

    /// <summary>
    /// Uploads the owner's photos not stored yet, oldest name first. Returns how many the server
    /// now holds. A server or network failure stops the uploads for this sync and leaves the rest
    /// queued; it does not fail the sync.
    /// </summary>
    public async Task<int> UploadPendingAsync(DeviceDatabase database, HttpClient http,
        Func<CancellationToken, Task<string?>> token, string owner, CancellationToken cancellationToken)
    {
        var pending = await PendingRowsAsync(database, owner, cancellationToken).ConfigureAwait(false);
        var uploaded = 0;
        foreach (var (id, url) in pending)
        {
            if (!WouldTry(id))
                continue;
            if (FilePath(owner, url) is not { } path
                || await ReadValidAsync(path, cancellationToken).ConfigureAwait(false) is not { } bytes)
            {
                logger.LogWarning("Scene photo upload skipped: the photo file is missing or not an image.");
                continue;
            }
            ScenePhotoUploaded? answer;
            try
            {
                answer = await PutAsync(http, token, id, bytes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or UnauthorizedAccessException
                or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("Scene photo uploads stopped for this sync: {Failure}.", ex.GetType().Name);
                return uploaded;
            }
            if (answer is null)
            {
                _refused[id] = true;
                continue;
            }
            if (ReferenceEquals(answer, Removed))
            {
                await DropRemovedAsync(database, id, url, path, cancellationToken).ConfigureAwait(false);
                continue;
            }
            await AdoptAsync(database, owner, id, url, path, answer.Url, cancellationToken).ConfigureAwait(false);
            uploaded++;
        }
        return uploaded;
    }

    /// <summary>
    /// How many of the owner's photos the next sync would try to upload: the ones
    /// <see cref="UploadPendingAsync"/> sends, so a photo that can never go (its file missing or
    /// not an image, an ID that is no GUID, refused for good this run) is not counted as waiting.
    /// </summary>
    public async Task<int> CountUploadableAsync(DeviceDatabase database, string owner,
        CancellationToken cancellationToken)
    {
        var pending = await PendingRowsAsync(database, owner, cancellationToken).ConfigureAwait(false);
        var count = 0;
        foreach (var (id, url) in pending)
        {
            if (WouldTry(id) && FilePath(owner, url) is { } path
                && await ReadValidAsync(path, cancellationToken).ConfigureAwait(false) is not null)
                count++;
        }
        if (count < pending.Count)
            logger.LogInformation("{Skipped} scene photos not uploaded yet will not be tried, so are not counted as waiting.",
                pending.Count - count);
        return count;
    }

    private bool WouldTry(string id) => !_refused.ContainsKey(id) && Guid.TryParse(id, out _);

    private static async Task<List<(string Id, string Url)>> PendingRowsAsync(DeviceDatabase database, string owner,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QueryAsync(
            """
            SELECT "Id", "Url" FROM "SceneImage"
            WHERE "UserProfileId" = @owner AND "Url" LIKE 'native-scene-image:%'
            ORDER BY "Id"
            """, reader => (reader.Str("Id"), reader.Str("Url")), cancellationToken, ("@owner", owner))
            .ConfigureAwait(false);
    }

    // The answer for a photo removed on another device after an earlier upload of it.
    private static readonly ScenePhotoUploaded Removed = new(string.Empty, string.Empty);

    /// <summary>
    /// A photo the server stored before (its answer lost) and the learner removed elsewhere since:
    /// it goes here too, unless the row changed meanwhile.
    /// </summary>
    private async Task DropRemovedAsync(DeviceDatabase database, string id, string url, string path,
        CancellationToken cancellationToken)
    {
        var dropped = await database.WriteAsync(async (connection, transaction) =>
            await connection.ExecuteAsync(transaction, "DELETE FROM \"SceneImage\" WHERE \"Id\" = @id AND \"Url\" = @url",
                cancellationToken, ("@id", id), ("@url", url)).ConfigureAwait(false) > 0,
            cancellationToken).ConfigureAwait(false);
        if (dropped)
            DeleteQuietly(path);
    }

    /// <summary>
    /// The server's answer, <see cref="Removed"/> when the photo was removed elsewhere, or null when
    /// it refused this photo for good. Throws
    /// <see cref="HttpRequestException"/> for a failure worth trying again (5xx, 401, 429).
    /// </summary>
    private async Task<ScenePhotoUploaded?> PutAsync(HttpClient http, Func<CancellationToken, Task<string?>> token,
        string id, byte[] bytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, ScenePhotos.Path(id))
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(
            ScenePhotos.ContentType(ScenePhotos.DetectExtension(bytes)!)!);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            await token(cancellationToken).ConfigureAwait(false)
                ?? throw new UnauthorizedAccessException("A photo upload needs a signed-in owner."));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return await response.Content.ReadFromJsonAsync(SyncJson.Default.ScenePhotoUploaded, cancellationToken)
                .ConfigureAwait(false) ?? throw new HttpRequestException("The photo upload had no answer.");
        if (response.StatusCode == HttpStatusCode.Gone)
            return Removed;
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict
            or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType)
        {
            logger.LogWarning("Scene photo upload refused ({Status}); the photo stays on this device.",
                (int)response.StatusCode);
            return null;
        }
        throw new HttpRequestException($"The photo upload answered {(int)response.StatusCode}.", null,
            response.StatusCode);
    }

    /// <summary>
    /// The row takes the stored URL and the file the stored name. A row the learner removed while
    /// the photo was on its way is removed on the server too.
    /// </summary>
    private async Task AdoptAsync(DeviceDatabase database, string owner, string id, string localUrl,
        string localPath, string storedUrl, CancellationToken cancellationToken)
    {
        var storedPath = FilePath(owner, storedUrl);
        var removed = await database.WriteAsync(async (connection, transaction) =>
        {
            if (await connection.ExecuteAsync(transaction,
                    "UPDATE \"SceneImage\" SET \"Url\" = @stored WHERE \"Id\" = @id AND \"Url\" = @local",
                    cancellationToken, ("@stored", storedUrl), ("@id", id), ("@local", localUrl)).ConfigureAwait(false) > 0
                || await connection.ExistsAsync(transaction, "SELECT 1 FROM \"SceneImage\" WHERE \"Id\" = @id",
                    cancellationToken, ("@id", id)).ConfigureAwait(false))
                return false;
            await EnqueueDeleteAsync(connection, transaction, owner, id, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        if (removed)
            DeleteQuietly(localPath);
        // After the row names the stored photo: a failed rename only costs a download later.
        else if (storedPath is not null && storedPath != localPath)
            MoveQuietly(localPath, storedPath);
    }

    /// <summary>
    /// Queues the removal of a scene image the server may hold (<c>sceneImage.delete</c>), in the
    /// transaction that removes the device's row.
    /// </summary>
    public static Task<string> EnqueueDeleteAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string id, CancellationToken cancellationToken) =>
        DeviceOutbox.EnqueueAsync(connection, transaction, owner, Contracts.Sync.SyncChangeKinds.SceneImageDelete,
            "SceneImage", id,
            System.Text.Json.JsonSerializer.Serialize(new Contracts.Sync.SyncSceneImageDelete(id),
                SyncJson.Default.SyncSceneImageDelete),
            DateTime.UtcNow, cancellationToken);

    /// <summary>Removes the file a removed row named, if it is one of these photos.</summary>
    public void DeleteFile(string owner, string? url)
    {
        if (FilePath(owner, url) is { } path)
            DeleteQuietly(path);
    }

    private static async Task<byte[]?> ReadValidAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > ScenePhotos.MaxBytes)
                return null;
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return ScenePhotos.DetectExtension(bytes) is null ? null : bytes;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task WriteAtomicAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Two views of the same photo may download it at once: each writes its own part file.
        var temp = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private void MoveQuietly(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The photo still shows from the server; only the offline copy is missing.
            logger.LogWarning(ex, "A scene photo file could not be renamed after its upload.");
        }
    }

    private void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "A scene photo file could not be removed.");
        }
    }

    [GeneratedRegex("^[0-9a-f]{32}\\.(png|jpg|gif|webp)$")]
    private static partial Regex LocalName();
}
