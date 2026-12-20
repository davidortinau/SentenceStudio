namespace SentenceStudio.Contracts.Media;

/// <summary>
/// Describe a Scene photos kept in the API's media storage (docs/sync-contract.md, "Scene photos").
/// A photo's <c>SceneImage</c> row holds <see cref="Scheme"/> and the photo's file name, the row's
/// ID without dashes and the format's extension: <c>scene-photo:{id:N}.{ext}</c>. Every client
/// fetches the bytes from <see cref="Path"/> with the learner's token and keeps them under the same
/// file name.
/// </summary>
public static class ScenePhotos
{
    /// <summary>The URL prefix of a photo kept in media storage.</summary>
    public const string Scheme = "scene-photo:";

    /// <summary>The largest photo kept, as the device photo picker already allowed.</summary>
    public const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>The upload, download and removal address of one photo, by the row's ID.</summary>
    public static string Path(string id) => "api/media/scene-images/" + Uri.EscapeDataString(id);

    public static bool IsStored(string? url) =>
        url?.StartsWith(Scheme, StringComparison.Ordinal) == true;

    /// <summary>The row's URL for a stored photo of <paramref name="id"/> in <paramref name="extension"/>.</summary>
    public static string Url(Guid id, string extension) => $"{Scheme}{FileName(id, extension)}";

    public static string FileName(Guid id, string extension) => $"{id:N}.{extension}";

    /// <summary>
    /// A photo's row ID in the one form every client makes it (<c>Guid.ToString()</c>: lowercase,
    /// with dashes). Another spelling of the same GUID would name a second row but the same file,
    /// so it is not a photo's ID.
    /// </summary>
    public static bool TryParseId(string? id, out Guid rowId) =>
        Guid.TryParseExact(id, "D", out rowId) && string.Equals(id, rowId.ToString("D"), StringComparison.Ordinal);

    /// <summary>
    /// The file name a stored photo's URL names, or null when the URL is not one this format makes
    /// (so it can never point outside the folder it is looked up in).
    /// </summary>
    public static string? FileNameOf(string? url)
    {
        if (!IsStored(url))
            return null;
        var name = url![Scheme.Length..];
        var dot = name.IndexOf('.');
        return dot == 32 && Guid.TryParseExact(name[..dot], "N", out _) && ContentType(name[(dot + 1)..]) is not null
            ? name
            : null;
    }

    /// <summary>The image formats every client shows, told by their first bytes; null for anything else.</summary>
    public static string? DetectExtension(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> png = [137, 80, 78, 71, 13, 10, 26, 10];
        if (data.Length >= png.Length && data[..png.Length].SequenceEqual(png))
            return "png";
        if (data.Length >= 3 && data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff)
            return "jpg";
        if (data.Length >= 6 && data[..3].SequenceEqual("GIF"u8) && data[3] == '8')
            return "gif";
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
            return "webp";
        return null;
    }

    public static string? ContentType(string extension) => extension switch
    {
        "png" => "image/png",
        "jpg" => "image/jpeg",
        "gif" => "image/gif",
        "webp" => "image/webp",
        _ => null,
    };
}

/// <summary>The answer to a stored upload: the row's ID and the URL its row holds.</summary>
public sealed record ScenePhotoUploaded(string Id, string Url);
