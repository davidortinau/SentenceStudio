using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Media;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// The source SceneImageService over the native owner's database, plus image
/// bytes. Every call names the owner and refuses an absent or inactive one; rows
/// carry their owner (phase 3 of docs/sync-all-tables-plan.md), and images saved
/// before that with no owner stay visible here and never sync (D3). The native
/// ApplicationDbContext also opens only the active owner's SQLite file
/// (NativeOwnerStores).
/// <para>
/// URL images (the source's only add path) are fetched without credentials
/// through <see cref="NativeRemotePhotoLoader"/> (HTTPS only, bounded). Photos
/// chosen in the system picker are stored as files under
/// <c>{AppData}/SceneImages/{owner}/</c>, named by their row's ID, and referenced by a
/// relative <c>native-scene-image:</c> URL until the device sync uploads them to the
/// API's media storage (docs/sync-contract.md, "Scene photos"); the row then holds a
/// <c>scene-photo:</c> URL and the file stays as the offline copy. A stored photo
/// taken on another device or uploaded elsewhere is downloaded on first view into the
/// same folder through <see cref="IDeviceScenePhotoLoader"/>.
/// </para>
/// </summary>
public sealed partial class NativeSceneImageStore : INativeSceneImageStore, IDisposable
{
    public const string LocalScheme = SceneImage.DevicePhotoScheme;
    public const int MaxImageBytes = ScenePhotos.MaxBytes;
    internal const string Folder = DeviceScenePhotos.FolderName;

    private readonly INativeSceneImageRows _rows;
    private readonly NativeActivityOwner _owner;
    private readonly IFileSystemService _files;
    private readonly ILogger<NativeSceneImageStore> _logger;
    private readonly NativeRemotePhotoLoader _remote;
    private readonly IDeviceScenePhotoLoader? _stored;

    public NativeSceneImageStore(INativeSceneImageRows rows, NativeActivityOwner owner,
        IFileSystemService files, ILogger<NativeSceneImageStore> logger,
        IDeviceScenePhotoLoader? stored = null)
        : this(rows, owner, files, logger,
            new NativeRemotePhotoLoader(MaxImageBytes, apiRoot: null, TimeSpan.FromSeconds(20)), stored)
    {
    }

    internal NativeSceneImageStore(INativeSceneImageRows rows, NativeActivityOwner owner,
        IFileSystemService files, ILogger<NativeSceneImageStore> logger,
        NativeRemotePhotoLoader remote, IDeviceScenePhotoLoader? stored = null)
    {
        _rows = rows;
        _owner = owner;
        _files = files;
        _logger = logger;
        _remote = remote;
        _stored = stored;
    }

    public async Task<IReadOnlyList<SceneImage>> ListAsync(string owner,
        CancellationToken cancellationToken)
    {
        if (!_owner.IsActive(owner))
            return [];
        return await _rows.ListAsync(owner, cancellationToken);
    }

    /// <summary>Source GetRandomAsync: a uniformly random row, or null when the gallery is empty.</summary>
    public async Task<SceneImage?> GetRandomAsync(string owner, CancellationToken cancellationToken)
    {
        var images = await ListAsync(owner, cancellationToken);
        return images.Count == 0 ? null : images[Random.Shared.Next(images.Count)];
    }

    /// <summary>Source AddImage (new SceneImage { Url }); only absolute HTTPS URLs can be shown natively.</summary>
    public async Task<SceneImage?> AddUrlAsync(string owner, string url,
        CancellationToken cancellationToken)
    {
        var trimmed = url?.Trim() ?? string.Empty;
        if (!IsSupportedRemoteUrl(trimmed))
            return null;
        return await SaveAsync(owner, new SceneImage { Url = trimmed }, cancellationToken);
    }

    public async Task<SceneImage?> AddPhotoAsync(string owner, NativeScenePickedPhoto photo,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (!_owner.IsActive(owner) || photo.Data is not { Length: > 0 and <= MaxImageBytes } data
            || DetectExtension(data) is not { } extension
            || OwnerDirectory(owner) is not { } directory)
            return null;
        Directory.CreateDirectory(directory);
        // The file is named by the row's ID: the name its stored copy keeps after the upload.
        var id = Guid.NewGuid();
        var name = ScenePhotos.FileName(id, extension);
        var path = Path.Combine(directory, name);
        await File.WriteAllBytesAsync(path, data, cancellationToken);
        try
        {
            var saved = await SaveAsync(owner, new SceneImage { Id = id.ToString(), Url = LocalScheme + name },
                cancellationToken);
            if (saved is null)
                TryDeleteFile(path);
            return saved;
        }
        catch
        {
            TryDeleteFile(path);
            throw;
        }
    }

    public async Task<int> DeleteAsync(string owner, IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken)
    {
        if (!_owner.IsActive(owner) || ids.Count == 0)
            return 0;
        var rows = await _rows.DeleteAsync(owner, ids, () => _owner.IsActive(owner), cancellationToken);
        if (rows.Count == 0)
            return 0;
        // The rows are gone; a file that cannot be removed is logged, not reported as a failed delete.
        foreach (var row in rows)
            if (LocalPath(owner, row.Url) is { } path)
                TryDeleteFile(path);
        return rows.Count;
    }

    public async Task<byte[]?> LoadBytesAsync(string owner, SceneImage image,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!_owner.IsActive(owner) || string.IsNullOrWhiteSpace(image.Url))
            return null;
        byte[]? bytes;
        if (image.Url.StartsWith(LocalScheme, StringComparison.Ordinal))
        {
            if (LocalPath(owner, image.Url) is not { } path || !File.Exists(path)
                || new FileInfo(path).Length > MaxImageBytes)
                return null;
            bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        }
        else if (ScenePhotos.IsStored(image.Url))
        {
            // The device's copy first (offline, fast); else the sync downloads and keeps it.
            if (LocalPath(owner, image.Url) is { } cached && File.Exists(cached)
                && new FileInfo(cached).Length <= MaxImageBytes)
                bytes = await File.ReadAllBytesAsync(cached, cancellationToken);
            else if (_stored is not null)
                bytes = await _stored.LoadAsync(owner, image.Id, image.Url, cancellationToken);
            else
                return null;
        }
        else
        {
            if (!Uri.TryCreate(image.Url, UriKind.Absolute, out var uri))
                return null;
            bytes = await _remote.LoadAsync(uri, cancellationToken);
        }
        return bytes is { Length: > 0 } && DetectExtension(bytes) is not null
            && _owner.IsActive(owner) ? bytes : null;
    }

    public static bool IsSupportedRemoteUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && NativeRemotePhotoLoader.CanRequest(uri, apiRoot: null);

    /// <summary>Image signatures the SwiftUI and Compose image views decode (the API keeps the same).</summary>
    internal static string? DetectExtension(ReadOnlySpan<byte> data) => ScenePhotos.DetectExtension(data);

    private async Task<SceneImage?> SaveAsync(string owner, SceneImage image,
        CancellationToken cancellationToken)
    {
        if (!_owner.IsActive(owner))
            return null;
        return await _rows.AddAsync(owner, image, cancellationToken);
    }

    /// <summary>Owner IDs are server GUIDs; anything else has no folder and fails closed.</summary>
    private string? OwnerDirectory(string owner) =>
        Guid.TryParse(owner, out var id)
            ? Path.Combine(_files.AppDataDirectory, Folder, id.ToString("N"))
            : null;

    /// <summary>
    /// A photo's file: a local URL, or a stored photo's copy, resolves only to a well-formed file
    /// name inside the owner's folder.
    /// </summary>
    internal string? LocalPath(string owner, string? url)
    {
        if (url is null || OwnerDirectory(owner) is not { } directory)
            return null;
        if (ScenePhotos.FileNameOf(url) is { } stored)
            return Path.Combine(directory, stored);
        if (!url.StartsWith(LocalScheme, StringComparison.Ordinal))
            return null;
        var name = url[LocalScheme.Length..];
        return LocalName().IsMatch(name) ? Path.Combine(directory, name) : null;
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "A scene photo file could not be removed.");
        }
    }

    [GeneratedRegex("^[0-9a-f]{32}\\.(png|jpg|gif|webp)$")]
    private static partial Regex LocalName();

    public void Dispose() => _remote.Dispose();
}
