using System.Security.Cryptography;
using System.Text;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Services.Numbers;

/// <summary>
/// The IDs every client and the server give Number Drill rows: name-based GUIDs, so the same
/// context, counter or mastery bucket has one ID everywhere.
/// </summary>
public static class NumberSyncIds
{
    private static readonly Guid Namespace = new("5b0a7f3e-2c1d-4e8a-9f6b-3d2c1b0a9e8f");

    private static string NameGuid(string name)
    {
        Span<byte> namespaceBytes = stackalloc byte[16];
        Namespace.TryWriteBytes(namespaceBytes, bigEndian: true, out _);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[16 + nameBytes.Length];
        namespaceBytes.CopyTo(input);
        nameBytes.CopyTo(input, 16);
        Span<byte> hash = stackalloc byte[20];
        SHA1.HashData(input, hash);
        var bytes = hash[..16].ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true).ToString();
    }

    public static string MasteryId(
        string userProfileId, string languageCode, string contextCode,
        string? counterId, NumberSystem system, string bucket)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
            throw new ArgumentException("A mastery row needs its owner.", nameof(userProfileId));
        return NameGuid(string.Join('\u001f', "number-mastery", userProfileId, languageCode,
            contextCode, counterId ?? string.Empty, system.ToString(), bucket));
    }

    public static string MasteryId(NumberMasteryProgress row) => MasteryId(
        row.UserProfileId, row.LanguageCode, row.ContextCode, row.CounterId, row.System, row.Bucket);

    public static string CounterId(string languageCode, string counter) =>
        NameGuid($"number-counter:{languageCode}:{counter}");

    public static string SubModeId(string code) => NameGuid($"number-submode:{code}");

    public static string ContextId(string code) => NameGuid($"number-context:{code}");
}
