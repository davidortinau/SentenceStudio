using System.Collections.Immutable;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public static class NativeWritingAccess
{
    public const string Screen = "native.writing.screen";
    public const string Loading = "native.writing.loading";
    public const string Empty = "native.writing.empty";
    public const string EmptyBack = "native.writing.empty.back";
    public const string Error = "native.writing.error";
    public const string Notices = "native.writing.notices";
    /// <summary>Notices are "native.writing.notice.{index}".</summary>
    public const string Notice = "native.writing.notice";
    public const string DismissNotices = "native.writing.notices.dismiss";
    public const string Subject = "native.writing.subject";
    public const string Action = "native.writing.action";
    public const string Title = "native.writing.title";
    public const string Progress = "native.writing.progress";
    public const string ChooseVocab = "native.writing.choose";
    public const string From = "native.writing.from";
    /// <summary>Vocabulary blocks are "native.writing.block.{index}".</summary>
    public const string Block = "native.writing.block";
    public const string Shuffle = "native.writing.shuffle";
    public const string Input = "native.writing.input";
    public const string Translate = "native.writing.translate";
    /// <summary>What the sentence says in the other language.</summary>
    public const string Meaning = "native.writing.meaning";
    public const string Grade = "native.writing.grade";
    /// <summary>The feedback on a sentence, with ".title", ".reason", ".scores" and its lines' ids as suffixes.</summary>
    public const string Feedback = "native.writing.feedback";
    public const string WriteAnother = "native.writing.another";
    public const string EndSession = "native.writing.end-session";
    /// <summary>The finish; its sentences are "native.writing.summary.{group}.{index}".</summary>
    public const string Summary = "native.writing.summary";
    public const string Continue = "native.writing.continue";
    public const string Done = "native.writing.done";
    public const string Back = "native.writing.back";
}

public static class NativeWritingText
{
    public const string Title = "Activity_Writing";
    public const string Loading = "Writing_LoadingVocab";
    public const string NoVocabulary = "Writing_NoVocab";
    public const string GoBack = "Common_GoBack";
    public const string NoMoreVocabulary = "Writing_NoMoreVocab";
    public const string Dismiss = "Writing_DismissNotices";
    // Source toasts (Writing.razor), localized instead of hard-coded English.
    public const string SelectResource = "Writing_SelectResource";
    public const string NoResourceVocabulary = "Writing_NoResourceVocab";
    public const string LoadFailed = "Writing_LoadFailed";
    public const string GradeFailed = "Writing_GradeFailed";
    public const string TranslateFailed = "Writing_TranslateFailed";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
}

/// <summary>One of the four target-language vocabulary blocks.</summary>
public sealed record NativeWritingBlock(int Index, string WordId, string Text)
{
    public string AccessibilityId => $"{NativeWritingAccess.Block}.{Index}";
}

/// <summary>What the sentence says in the other language. <paramref name="InTarget"/> when the learner wrote it in their own.</summary>
public sealed record NativeWritingMeaning(string Text, bool InTarget);

/// <summary>
/// Phases: Loading (spinner), Ready (a sentence to write, or the feedback on
/// the last one), Summary (the finish), Empty (no usable vocabulary or load failure; Go Back), Blocked
/// (owner absent/changed or launch refused). Destination becomes TodaysPlan
/// after Back/Done.
/// </summary>
public sealed record NativeWritingState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    ImmutableArray<NativeWritingBlock> Blocks = default,
    ImmutableArray<WrittenSentence> Sentences = default,
    WrittenSentence? Feedback = null,
    NativeWritingMeaning? Meaning = null,
    string Draft = "",
    bool IsGrading = false,
    bool IsTranslating = false,
    string TargetLanguage = "",
    string NativeLanguage = "",
    ImmutableArray<NativeMessage> Notices = default,
    string? ErrorKey = null,
    bool HasPendingSync = false,
    WritingWordsFrom? From = null)
{
    public const int EndSessionThreshold = WritingText.Sentences;

    public int GradedCount => Sentences.IsDefault ? 0 : Sentences.Length;

    /// <summary>A sentence is being written; otherwise the last one's feedback is on screen.</summary>
    public bool IsWriting => Phase == NativePhase.Ready && Feedback is null;

    /// <summary>The sentence on screen, from 1.</summary>
    public int Number => GradedCount + (Feedback is null ? 1 : 0);

    public ImmutableArray<VocabQuizMark> Marks => WritingText.Marks(GradedCount, Feedback is null);

    public bool CanGrade => IsWriting && !IsGrading
        && !string.IsNullOrWhiteSpace(Draft);

    public bool CanTranslate => IsWriting && !IsGrading && !IsTranslating && Meaning is null
        && !string.IsNullOrWhiteSpace(Draft);

    /// <summary>
    /// After three graded sentences, also while a grade is in flight; that
    /// grade still lands in the finish.
    /// </summary>
    public bool CanEndSession => Phase == NativePhase.Ready
        && GradedCount >= EndSessionThreshold;

    /// <summary>
    /// "Keep writing" waits for an in-flight grade, so the grade is
    /// recorded and counted in the session it was submitted in, not the next.
    /// </summary>
    public bool CanContinue => Phase == NativePhase.Summary && !IsGrading;
}

/// <summary>
/// AI port for Writing: the source GradeSentence (Reasoning tier, minimal
/// effort, no meaning or target word) and Translate templates, through the
/// owner-bound native gateway.
/// </summary>
public interface INativeWritingAi
{
    Task<GradeResponse?> GradeAsync(string owner, string sentence,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken);

    /// <param name="nativeLanguage">The language to translate into.</param>
    Task<string?> TranslateAsync(string owner, string text, string nativeLanguage, CancellationToken cancellationToken);
}
