using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Services.Starting;

/// <summary>
/// What someone chose before there was an account to save it for: no database has it, only the app's own
/// preferences or the browser's storage (<see cref="IStartDraftStore"/>).
/// </summary>
/// <param name="Id">Made once; the saved rows' IDs come from it and the owner (<see cref="SyncIds.StartResource"/>).</param>
/// <param name="LanguagesChosen">The first screen was answered; the two languages before that are only what it showed.</param>
/// <param name="Tapped">The tapped words' terms, in the order they were tapped.</param>
/// <param name="WordsDone">The word screen was answered, with words or without.</param>
/// <param name="For">A key of the address it was first used with, so another account is asked before it gets the words. It names nobody.</param>
/// <param name="Agreed">The words are for this account: the question was answered with yes, or they were tapped while it was signed in.</param>
/// <param name="SettingUp">This draft is setting the account up, which then no longer looks new.</param>
/// <param name="Level">The words by level they asked for, all up to this one (<see cref="LevelWords"/>); 0 for none.</param>
public sealed record StartDraft(
    int Version, string Id, string Learning, string ExplainIn, bool LanguagesChosen,
    IReadOnlyList<string> Tapped, bool WordsDone, string? For,
    bool Agreed = false, bool SettingUp = false, int Level = 0)
{
    public const int CurrentVersion = 1;
    public const string StorageKey = "start_draft";

    public static StartDraft New(string learning, string explainIn) =>
        new(CurrentVersion, Guid.NewGuid().ToString(), learning, explainIn, false, [], false, null);

    public string ToStored() => JsonSerializer.Serialize(this, StartDraftJson.Default.StartDraft);

    /// <summary>A stored draft; null for none, an unreadable one, another version or a language the app does not list.</summary>
    public static StartDraft? FromStored(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return null;
        StartDraft? draft;
        try
        {
            draft = JsonSerializer.Deserialize(stored, StartDraftJson.Default.StartDraft);
        }
        catch (JsonException)
        {
            return null;
        }
        return draft is { Version: CurrentVersion, Id.Length: > 0, Tapped: not null }
            && LearnerProfileOptions.TargetLanguages.Contains(draft.Learning)
            && LearnerProfileOptions.Languages.Contains(draft.ExplainIn)
            ? draft : null;
    }

    internal StartDraft UsedWith(string account) => this with { For = Key(account) };

    /// <summary>Whether it was used with another account than this one.</summary>
    internal bool IsAnothers(string account) => For is not null && For != Key(account);

    /// <summary>Whether the stored draft is setting this account up, which then only looks as if somebody had.</summary>
    public static bool IsSettingUp(string? stored, string? account) =>
        FromStored(stored) is { SettingUp: true } draft && (string.IsNullOrWhiteSpace(account) || !draft.IsAnothers(account));

    private string Key(string account) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Id + "\u001f" + account.Trim().ToLowerInvariant())), 0, 16).ToLowerInvariant();
}

[JsonSerializable(typeof(StartDraft))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class StartDraftJson : JsonSerializerContext;

/// <summary>
/// Where the one draft is kept: a device's preferences (<see cref="PreferencesStartDraftStore"/>), and on the web the
/// visitor's browser, never the server's preferences, which every visitor shares.
/// </summary>
public interface IStartDraftStore
{
    Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default);

    Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default);

    Task RemoveAsync(CancellationToken cancellationToken = default);
}

/// <summary>The draft in a device's own preferences.</summary>
public sealed class PreferencesStartDraftStore(IPreferencesService preferences) : IStartDraftStore
{
    public Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(StartDraft.FromStored(preferences.Get(StartDraft.StorageKey, string.Empty)));

    public Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default)
    {
        preferences.Set(StartDraft.StorageKey, draft.ToStored());
        return Task.CompletedTask;
    }

    public Task RemoveAsync(CancellationToken cancellationToken = default)
    {
        preferences.Remove(StartDraft.StorageKey);
        return Task.CompletedTask;
    }
}
