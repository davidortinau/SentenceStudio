using System.Collections.Immutable;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public static class NativeWordAssociationAccess
{
    public const string Screen = "native.word-association.screen";
    public const string Loading = "native.word-association.loading";
    public const string Empty = "native.word-association.empty";
    public const string EmptyBack = "native.word-association.empty.back";
    public const string Error = "native.word-association.error";
    /// <summary>Notices are "native.word-association.notice.{index}".</summary>
    public const string Notice = "native.word-association.notice";
    public const string Notices = "native.word-association.notices";
    public const string DismissNotices = "native.word-association.notices.dismiss";
    public const string Subject = "native.word-association.subject";
    public const string Action = "native.word-association.action";
    public const string Title = "native.word-association.title";
    public const string Progress = "native.word-association.progress";
    public const string Instructions = "native.word-association.instructions";
    public const string Target = "native.word-association.target";
    public const string NativeTerm = "native.word-association.native";
    /// <summary>Answers are "native.word-association.clue.{index}" with ".text", ".points", ".explanation" and ".remove" suffixes.</summary>
    public const string Clue = "native.word-association.clue";
    /// <summary>How many of the checked answers go with the word.</summary>
    public const string WordScore = "native.word-association.word-score";
    public const string Input = "native.word-association.input";
    public const string Add = "native.word-association.add";
    public const string Grade = "native.word-association.grade";
    public const string AddMore = "native.word-association.add-more";
    /// <summary>The next word, or the finish after the last one.</summary>
    public const string Next = "native.word-association.next";
    public const string Skip = "native.word-association.skip";
    /// <summary>The finish; its words are "native.word-association.summary.word.{index}".</summary>
    public const string Summary = "native.word-association.summary";
    public const string PlayAgain = "native.word-association.play-again";
    public const string Done = "native.word-association.done";
    public const string Back = "native.word-association.back";
}

public static class NativeWordAssociationText
{
    public const string Title = "Activity_WordAssociation";
    public const string Loading = "WordAssoc_LoadingVocab";
    public const string NoVocabulary = "WordAssoc_NoVocab";
    public const string GoBack = "Common_GoBack";
    // Source hard-coded toasts and labels (WordAssociation.razor), localized.
    public const string NoResourceVocabulary = "WordAssoc_NoResourceVocab";
    public const string LoadFailed = "WordAssoc_LoadFailed";
    public const string GradeFailed = "WordAssoc_GradeFailed";
    public const string SomeNotChecked = "WordAssoc_SomeNotChecked";
    public const string Dismiss = "Writing_DismissNotices";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
}

/// <summary>One answer for the current word; one that is not checked yet can be removed. <paramref name="Grade"/> is null until it is.</summary>
public sealed record NativeWordAssociationClue(int Index, string Text, ClueGrade? Grade)
{
    public string AccessibilityId => $"{NativeWordAssociationAccess.Clue}.{Index}";
}

/// <summary>
/// Phases: Loading, Ready (one word: answers being written, or the checked ones),
/// Summary (the finish), Empty (no vocabulary or load failure; Go Back),
/// Blocked (owner absent or changed). Destination becomes TodaysPlan after
/// Back / Done / Go Back (the Dashboard).
/// </summary>
public sealed record NativeWordAssociationState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    int Index = 0,
    int WordCount = 0,
    string TargetTerm = "",
    string? NativeTerm = null,
    ImmutableArray<NativeWordAssociationClue> Clues = default,
    string Draft = "",
    bool IsGrading = false,
    bool IsChecked = false,
    ImmutableArray<bool> Answered = default,
    ImmutableArray<AssociationWord> Words = default,
    AssociationBest Best = AssociationBest.None,
    string TargetLanguage = "",
    ImmutableArray<NativeMessage> Notices = default,
    string? ErrorKey = null,
    bool HasPendingSync = false)
{
    private ImmutableArray<NativeWordAssociationClue> SafeClues => Clues.IsDefault ? [] : Clues;

    /// <summary>The answers not checked yet, over the line they were typed on.</summary>
    public ImmutableArray<NativeWordAssociationClue> Waiting => [.. SafeClues.Where(clue => clue.Grade is null)];

    public ImmutableArray<NativeWordAssociationClue> Checked => [.. SafeClues.Where(clue => clue.Grade is not null)];

    /// <summary>What Check would check: the waiting answers and the one still being typed.</summary>
    public int WaitingCount => Waiting.Length + (string.IsNullOrWhiteSpace(Draft) ? 0 : 1);

    public bool IsLastWord => Index >= WordCount - 1;

    /// <summary>Answers are being written; otherwise the checked ones are on screen.</summary>
    public bool IsWriting => Phase == NativePhase.Ready && !IsChecked;

    public bool CanAddClue => IsWriting && !IsGrading && !string.IsNullOrWhiteSpace(Draft);

    public bool CanGrade => IsWriting && !IsGrading && WaitingCount > 0;

    /// <summary>Nothing was written for this word, so going on skips it.</summary>
    public bool CanSkip => IsWriting && !IsGrading && SafeClues.Length == 0 && string.IsNullOrWhiteSpace(Draft);

    /// <summary>Every answer to the word is checked and none is being typed.</summary>
    public bool CanAdvance => Phase == NativePhase.Ready && !IsGrading && WaitingCount == 0;

    public ImmutableArray<VocabQuizMark> Marks => [.. Enumerable.Range(0, WordCount).Select(at =>
        !Answered.IsDefault && at < Answered.Length && Answered[at] ? VocabQuizMark.Right : at == Index ? VocabQuizMark.Current : VocabQuizMark.Ahead)];
}

/// <summary>
/// AI port for Word Association: the source GradeWordAssociation template
/// sent at the Reasoning tier (WordAssociationService.GradeCluesAsync)
/// through the owner-bound native gateway.
/// </summary>
public interface INativeWordAssociationAi
{
    Task<WordAssociationGradeResponse?> GradeAsync(string owner, string targetTerm,
        string? nativeTerm, IReadOnlyList<string> clues, string targetLanguage,
        string nativeLanguage, CancellationToken cancellationToken);
}

/// <summary>
/// Owner-bound AI prompt at the Reasoning tier with the server's default
/// reasoning effort, for source callers of AiService.SendPrompt(prompt, AiTier.Reasoning).
/// </summary>
public interface IOwnerBoundNativeReasoningAiGateway
{
    Task<T?> SendReasoningPromptAsync<T>(
        string owner, string prompt, CancellationToken cancellationToken);
}
