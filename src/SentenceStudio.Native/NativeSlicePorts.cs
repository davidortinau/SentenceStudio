using System.Collections.Immutable;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// How a sync ended. <see cref="DownloadFailed"/> is a failure too: the server answered this
/// sync's upload, then bringing its changes down failed (DeviceSyncFailure).
/// </summary>
public enum NativeSyncOutcome { Confirmed, Offline, Unconfirmed, DownloadFailed }

/// <summary>
/// A completed TriggerSyncAsync task is not a success receipt: the current SyncService
/// catches remote errors and returns normally. A head must supply a verified outcome
/// before this slice treats an absent local profile as an onboarding decision.
/// </summary>
public interface INativeSyncReadiness
{
    Task<NativeSyncOutcome> SynchronizeAsync(string userId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves each time a sync applied downloaded rows to this device's database (readiness
    /// or background trigger). A reader that captured it before reading compares it at use
    /// time to know whether its rows predate a download. A port that never downloads keeps 0.
    /// </summary>
    long SyncGeneration => 0;
}

/// <summary>
/// Shared must compare-and-create the scoped local-day plan atomically.
/// Calling GenerateTodayAsync after a separate GetTodayAsync is unsafe:
/// a competing writer can create a plan between them, and regeneration
/// currently deletes displaced work.
/// </summary>
public interface INativePlanCreation
{
    Task<NativePlanCreateResult> CreateIfAbsentAsync(
        string userId, DateOnly localDate, CancellationToken cancellationToken);
}

public sealed record NativePlanCreateResult(TodaysPlanDto Plan, bool Created);

/// <summary>
/// Shared scoring must persist progress, learning context, and a unique
/// (owner, launch context, turn) receipt atomically. A replay returns the
/// same receipt without applying the attempt twice.
/// </summary>
public interface INativeQuizAttemptCommitter
{
    Task<NativeQuizCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId, CancellationToken cancellationToken);

    Task<NativeQuizCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId,
        VocabularyAttempt attempt, CancellationToken cancellationToken);

    /// <summary>
    /// The ids of the words this owner answered under the launch context, from the receipts of
    /// the run saved as <paramref name="sourceSessionId"/>: receipts written since that run
    /// started, not those of an earlier run that used the same row. Fresh words after a resumed
    /// quiz leaves these out (issue 532).
    /// </summary>
    Task<IReadOnlySet<string>> FindAnsweredWordIdsAsync(
        string userId, string launchContextKey, string sourceSessionId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Source quiz choice construction currently lives inside VocabQuiz.razor.
/// The platform-independent source implementation must enforce distinct,
/// owner-reachable distractors and exclude the correct answer before registration.
/// </summary>
public interface INativeQuizChoices
{
    Task<ImmutableArray<NativeQuizChoice>> CreateAsync(
        string userId, VocabularyWord question, IReadOnlyList<VocabularyWord> reachableWords,
        bool promptUsesNativeLanguage, CancellationToken cancellationToken);
}

/// <summary>
/// The non-focus due/known/grace-period selection in VocabQuiz.razor needs
/// a Shared owner-scoped implementation before native can reuse that path.
/// Focus-card selection uses the existing FocusVocabularySelection helper.
/// </summary>
public interface INativeQuizEligibility
{
    Task<NativeQuizEligibilityResult> SelectAsync(
        string userId, bool dueOnly,
        IReadOnlyList<VocabularyQuizItem> candidates,
        CancellationToken cancellationToken);
}

public sealed record NativeQuizEligibilityResult(
    IReadOnlyList<VocabularyQuizItem> Batch,
    bool AllMastered);

/// <summary>Reuses the source Text and MC evaluation, never a native copy of the grading rule.</summary>
public interface INativeQuizGrader
{
    /// <param name="answerLanguage">The language typed in when it is the one being learned; null otherwise.</param>
    Task<FuzzyMatchResult> EvaluateAsync(
        string userId, string mode, string answer,
        string expectedAnswer, CancellationToken cancellationToken,
        string? answerLanguage = null, IEnumerable<string>? otherWords = null);
}

public interface INativeQuizSentenceGrader
{
    Task<VocabQuizSentenceGrade> GradeAsync(
        string userId, string sentence, VocabularyWord word,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken);
}

public interface INativeQuizSentenceCommitter
{
    Task<NativeQuizSentenceCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId,
        string submissionId, CancellationToken cancellationToken);

    Task<NativeQuizSentenceCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId,
        string submissionId, IReadOnlyList<VocabQuizSentenceGrade> results,
        CancellationToken cancellationToken);
}

/// <summary>Platform media adapters report playback only after it actually succeeds.</summary>
public interface INativeQuizMedia
{
    Task<bool> CanPlayPromptAsync(string text, string language, CancellationToken cancellationToken);
    Task<bool> PlayPromptAsync(string text, string language, CancellationToken cancellationToken);
    Task<bool> CanShowPhotoAsync(string photoUri, CancellationToken cancellationToken);
    Task<NativeQuizPhotoAsset?> LoadPhotoAsync(string photoUri, CancellationToken cancellationToken) =>
        Task.FromResult<NativeQuizPhotoAsset?>(null);
    void StopPlayback() { }
}

internal sealed class UnconfirmedNativeSyncReadiness(
    SentenceStudio.Abstractions.IConnectivityService connectivity) : INativeSyncReadiness
{
    public Task<NativeSyncOutcome> SynchronizeAsync(string userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Sync requires an authenticated owner.");
        cancellationToken.ThrowIfCancellationRequested();
        if (!connectivity.IsInternetAvailable)
            return Task.FromResult(NativeSyncOutcome.Offline);
        // SyncService.TriggerSyncAsync catches remote failures and can push local
        // changes. Without an owner-bound success receipt, doing either here
        // would be a false readiness signal or an unauthorized side effect.
        return Task.FromResult(NativeSyncOutcome.Unconfirmed);
    }
}

public sealed class NativePendingWrites : SentenceStudio.Native.Device.Stores.IDevicePendingWrites
{
    private const string PendingKeyPrefix = "native_sync_pending_v1_";
    private const string RevisionKeyPrefix = "native_sync_revision_v1_";
    private readonly object _gate = new();
    private SentenceStudio.Abstractions.IPreferencesService? _preferences;

    /// <summary>
    /// Raised with the owner after their pending flag was set again or cleared. Raised outside
    /// the lock and on the caller's thread, which may be any thread.
    /// </summary>
    internal event Action<string>? Changed;

    public NativePendingWrites() { }

    internal NativePendingWrites UsePersistentStore(
        SentenceStudio.Abstractions.IPreferencesService preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        lock (_gate)
        {
            if (_preferences is not null && !ReferenceEquals(_preferences, preferences))
                throw new InvalidOperationException("Native sync tracking is already bound to another store.");
            _preferences = preferences;
        }
        return this;
    }

    internal long Revision(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
            return Store.Get(RevisionKeyPrefix + userId, 0L);
    }

    internal bool IsPending(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
            return Store.Get(PendingKeyPrefix + userId, false);
    }

    internal void RestoreUnmarkedCommittedTurns(string userId, int committedTurns)
    {
        if (committedTurns <= 0)
            return;
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
        {
            if (Store.Get(RevisionKeyPrefix + userId, 0L) != 0)
                return;

            Store.Set(PendingKeyPrefix + userId, true);
            Store.Set(RevisionKeyPrefix + userId, 1L);
        }
        Changed?.Invoke(userId);
    }

    void SentenceStudio.Native.Device.Stores.IDevicePendingWrites.MarkPending(string owner) => MarkPending(owner);

    internal void MarkPending(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
        {
            var nextRevision = checked(Store.Get(RevisionKeyPrefix + userId, 0L) + 1);
            Store.Set(PendingKeyPrefix + userId, true);
            Store.Set(RevisionKeyPrefix + userId, nextRevision);
        }
        Changed?.Invoke(userId);
    }

    internal void MarkConfirmedIfUnchanged(string userId, long revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
        {
            var currentRevision = Store.Get(RevisionKeyPrefix + userId, 0L);
            if (revision != currentRevision)
                return;

            Store.Set(RevisionKeyPrefix + userId, checked(currentRevision + 1));
            Store.Set(PendingKeyPrefix + userId, false);
        }
        Changed?.Invoke(userId);
    }

    private SentenceStudio.Abstractions.IPreferencesService Store =>
        _preferences ?? throw new InvalidOperationException(
            "Native sync tracking requires the persistent preference store registered by AddSentenceStudioNativeSlice.");
}

internal sealed class UnavailableNativeQuizAttemptCommitter : INativeQuizAttemptCommitter
{
    private const string MissingSeam =
        "Shared vocabulary progress has no atomic owner/context/turn receipt; refusing an attempt that could be double-counted.";

    public Task<NativeQuizCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId, CancellationToken cancellationToken)
        => throw new NotSupportedException(MissingSeam);

    public Task<NativeQuizCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId,
        VocabularyAttempt attempt, CancellationToken cancellationToken)
        => throw new NotSupportedException(MissingSeam);

    public Task<IReadOnlySet<string>> FindAnsweredWordIdsAsync(
        string userId, string launchContextKey, string sourceSessionId,
        CancellationToken cancellationToken)
        => throw new NotSupportedException(MissingSeam);
}

internal sealed class UnavailableNativePlanCreation : INativePlanCreation
{
    public Task<NativePlanCreateResult> CreateIfAbsentAsync(
        string userId, DateOnly localDate, CancellationToken cancellationToken)
        => throw new NotSupportedException(
            "Shared IPlanService has no atomic owner/date create-if-absent; refusing a generation race that could delete prior work.");
}

internal sealed class UnavailableNativeQuizChoices : INativeQuizChoices
{
    public Task<ImmutableArray<NativeQuizChoice>> CreateAsync(
        string userId, VocabularyWord question, IReadOnlyList<VocabularyWord> reachableWords,
        bool promptUsesNativeLanguage, CancellationToken cancellationToken)
        => throw new NotSupportedException(
            "Shared quiz distractor selection must be extracted from VocabQuiz.razor before native multiple choice can launch.");
}

internal sealed class UnavailableNativeQuizEligibility : INativeQuizEligibility
{
    public Task<NativeQuizEligibilityResult> SelectAsync(
        string userId, bool dueOnly, IReadOnlyList<VocabularyQuizItem> candidates,
        CancellationToken cancellationToken)
        => throw new NotSupportedException(
            "Shared non-focus quiz eligibility must be extracted from VocabQuiz.razor.");
}

internal sealed class UnavailableNativeQuizGrader : INativeQuizGrader
{
    public Task<FuzzyMatchResult> EvaluateAsync(
        string userId, string mode, string answer,
        string expectedAnswer, CancellationToken cancellationToken,
        string? answerLanguage = null, IEnumerable<string>? otherWords = null)
        => throw new NotSupportedException(
            "Shared Vocab Quiz MC/Text grading must be extracted from VocabQuiz.razor.");
}

internal sealed class UnavailableNativeQuizSentenceGrader : INativeQuizSentenceGrader
{
    public Task<VocabQuizSentenceGrade> GradeAsync(
        string userId, string sentence, VocabularyWord word,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken) =>
        Task.FromException<VocabQuizSentenceGrade>(
            new InvalidOperationException("The authenticated sentence grader is offline."));
}

internal sealed class UnavailableNativeQuizSentenceCommitter : INativeQuizSentenceCommitter
{
    public Task<NativeQuizSentenceCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId,
        string submissionId, CancellationToken cancellationToken) =>
        Task.FromResult<NativeQuizSentenceCommitReceipt?>(null);

    public Task<NativeQuizSentenceCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId, string submissionId,
        IReadOnlyList<VocabQuizSentenceGrade> results, CancellationToken cancellationToken) =>
        Task.FromException<NativeQuizSentenceCommitReceipt>(
            new InvalidOperationException("The owner-scoped sentence receipt writer is unavailable."));
}

internal sealed class UnavailableNativeQuizMedia : INativeQuizMedia
{
    public Task<bool> CanPlayPromptAsync(string text, string language, CancellationToken cancellationToken)
        => Task.FromResult(false);

    public Task<bool> PlayPromptAsync(string text, string language, CancellationToken cancellationToken)
        => Task.FromResult(false);

    public Task<bool> CanShowPhotoAsync(string photoUri, CancellationToken cancellationToken)
        => Task.FromResult(false);
}

public enum NativeProfileRemoteOutcome { Saved, Rejected, TransportFailure, Unavailable }

/// <summary>
/// The profile fields the native Profile form saves. The display language, the session length
/// and the level are not among them: they are study settings (docs/settings-by-language.md),
/// and the server leaves each as stored when a save does not carry it.
/// </summary>
public sealed record NativeProfileFields(string Name, string NativeLanguage, string TargetLanguage);

/// <summary>
/// A profile save's outcome. <see cref="Saved"/> carries the values the server
/// stored, which are the only values a device may keep locally.
/// </summary>
public sealed record NativeProfileSaveResult(
    NativeProfileRemoteOutcome Outcome, NativeProfileFields? Saved = null, string? Email = null);

/// <summary>
/// Native UserProfile sync is download-only. Onboarding choices and profile edits
/// must reach the server through the owner-checked profile API before they are
/// kept locally.
/// </summary>
public interface INativeProfileRemoteStore
{
    Task<NativeProfileRemoteOutcome> SaveOnboardingAsync(
        string owner, NativeOnboardingDraft draft, CancellationToken cancellationToken);

    /// <summary>Saves the signed-in learner's own profile fields (PUT /api/v1/profile/me).</summary>
    Task<NativeProfileSaveResult> SaveProfileAsync(
        string owner, NativeProfileFields fields, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the signed-in learner's Learning mode (PUT /api/v1/profile/me/learning-mode,
    /// docs/known-words-plan.md); the device then receives it with the profile.
    /// </summary>
    Task<NativeProfileRemoteOutcome> SaveLearningModeAsync(
        string owner, SentenceStudio.Shared.Models.LearningMode mode, CancellationToken cancellationToken) =>
        Task.FromResult(NativeProfileRemoteOutcome.Unavailable);

    /// <summary>
    /// Saves the signed-in learner's session length or display language for all languages, the
    /// one given and nothing else (PUT /api/v1/profile/me/study-settings,
    /// docs/settings-by-language.md). Saved means the server accepted the request, and it
    /// accepts one only by storing the value sent.
    /// </summary>
    Task<NativeProfileRemoteOutcome> SaveStudySettingAsync(
        string owner, int? preferredSessionMinutes, string? displayLanguage, CancellationToken cancellationToken) =>
        Task.FromResult(NativeProfileRemoteOutcome.Unavailable);
}

internal sealed class UnavailableNativeProfileRemoteStore : INativeProfileRemoteStore
{
    public Task<NativeProfileRemoteOutcome> SaveOnboardingAsync(
        string owner, NativeOnboardingDraft draft, CancellationToken cancellationToken) =>
        Task.FromResult(NativeProfileRemoteOutcome.Unavailable);

    public Task<NativeProfileSaveResult> SaveProfileAsync(
        string owner, NativeProfileFields fields, CancellationToken cancellationToken) =>
        Task.FromResult(new NativeProfileSaveResult(NativeProfileRemoteOutcome.Unavailable));
}
