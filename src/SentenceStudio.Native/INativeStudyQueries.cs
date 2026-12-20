using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// What the Study screen's presenter reads and writes directly (<see cref="NativeDashboardPresenter"/>),
/// beside the store interfaces it already uses. <see cref="EfNativeStudyQueries"/> is today's EF code;
/// the device build uses plain SQL (<c>DeviceNativeStudyQueries</c>). The lease is passed so the EF
/// version keeps reading through the lease's context (and its open transaction); the device version
/// reads the owner's own database and ignores it.
/// </summary>
public interface INativeStudyQueries
{
    /// <summary>Throws when plan regeneration cannot run on this storage.</summary>
    void RequireRegenerationSupport(NativeStudyScope scope);

    /// <summary>The serializable transaction a regeneration (read, replace, read titles) runs in.</summary>
    Task<INativeStudyTransaction> BeginRegenerationAsync(NativeStudyScope scope, CancellationToken cancellationToken);

    Task<NativeResourcePresence> GetResourcePresenceAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    Task<bool> HasVocabularyWordsAsync(NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    /// <summary>The owner's target language, trimmed; null when there is no profile or language.</summary>
    Task<string?> GetTargetLanguageAsync(NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    /// <summary>A resource of the owner's own (not a smart list), a skill, or a word in the language.</summary>
    Task<bool> HasStudyContentAsync(
        NativeStudyScope scope, string owner, string language, CancellationToken cancellationToken);

    Task<NativeStudyProfile?> GetStudyProfileAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ContentLanguagesAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    Task<IReadOnlyList<NativeNumberMasteryRow>> GetKoreanNumberMasteryAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> GetOwnedResourceTitlesAsync(
        NativeStudyScope scope, string owner, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken);

    /// <summary>The owner's stage changes since <paramref name="sinceUtc"/>, of words in the target language.</summary>
    Task<IReadOnlyList<NativeStageChange>> GetStageChangesSinceAsync(
        NativeStudyScope scope, string owner, DateTime sinceUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<SelfStudyRecent>> GetRecentSelfStudyAsync(
        NativeStudyScope scope, string owner, string language, int take, CancellationToken cancellationToken);

    /// <summary>Adds the combination, or moves an existing one to <paramref name="now"/>.</summary>
    Task RecordSelfStudyAsync(
        NativeStudyScope scope, string owner, string id, string language, string resourceIds, string? skillId,
        DateTime now, CancellationToken cancellationToken);

    /// <summary>Saves the Quick Start's skill for the owner; returns its ID, or empty when it was not saved.</summary>
    Task<string> SaveStarterSkillAsync(SkillProfile skill, string owner, CancellationToken cancellationToken);
}

public interface INativeStudyTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

public readonly record struct NativeResourcePresence(bool Any, bool Own);

public sealed record NativeStudyProfile(
    string? Name, string? TargetLanguage, string? TargetLanguages, string? NativeLanguage);

public sealed record NativeNumberMasteryRow(string ContextCode, int CorrectCount, int TotalCount, DateTime DueDate);

public sealed record NativeStageChange(string WordId, VocabularyStage From, VocabularyStage To, DateTime At);

/// <summary>
/// The plan lease a Study query runs under. The EF queries read through its context (and the
/// transaction open on it); the device queries ignore it.
/// </summary>
public sealed class NativeStudyScope
{
    internal NativeStudyScope(NativePlanLease lease) => Lease = lease;

    internal NativePlanLease Lease { get; }
}
