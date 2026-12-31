using System.Collections.Immutable;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public static class NativeClozeAccess
{
    public const string Screen = "native.cloze.screen";
    public const string Loading = "native.cloze.loading";
    public const string Sentence = "native.cloze.sentence";
    public const string Translation = "native.cloze.translation";
    public const string Feedback = "native.cloze.feedback";
    public const string Notice = "native.cloze.notice";
    /// <summary>Choice buttons are "native.cloze.choice.{index}".</summary>
    public const string Choice = "native.cloze.choice";
    public const string Subject = "native.cloze.subject";
    public const string Action = "native.cloze.action";
    public const string Title = "native.cloze.title";
    public const string Progress = "native.cloze.progress";
    public const string Instruction = "native.cloze.instruction";
    public const string Answer = "native.cloze.answer";
    public const string ShowChoices = "native.cloze.show-choices";
    public const string TypeInstead = "native.cloze.type-instead";
    /// <summary>Plays the whole sentence, once it is answered.</summary>
    public const string Hear = "native.cloze.hear";
    public const string Submit = "native.cloze.go";
    public const string Next = "native.cloze.next";
    public const string Summary = "native.cloze.summary";
    public const string ContinuePractice = "native.cloze.continue";
    public const string Done = "native.cloze.done";
    public const string Empty = "native.cloze.empty";
    public const string EmptyBack = "native.cloze.empty.back";
    public const string Error = "native.cloze.error";
    public const string Back = "native.cloze.back";
}

public static class NativeClozeText
{
    public const string Title = "Activity_Cloze";
    public const string Loading = "Cloze_LoadingSentences";
    public const string NoSentences = "Cloze_NoSentences";
    public const string GoBack = "Common_GoBack";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
    public const string GenerationFailed = "NativeCloze_GenerationFailed";
    public const string Blank = "NativeCloze_Blank";
}

public static class NativeClozeInputMode
{
    public const string Text = "Text";
    public const string MultipleChoice = "MultipleChoice";
}

/// <summary>
/// One AI cloze sentence after the source self-healing (ClozureService):
/// <see cref="Answer"/> is the as-used form, <see cref="Options"/> holds
/// exactly the repaired guesses, and <see cref="Word"/> is the owner's linked
/// vocabulary word when the dictionary form matched one.
/// </summary>
public sealed record NativeClozeChallenge(
    string SentenceText,
    string Translation,
    string DictionaryForm,
    string Answer,
    ImmutableArray<string> Options,
    VocabularyWord? Word)
{
    /// <summary>The blank every client shows in place of the answer.</summary>
    public const string BlankMarker = ClozureAnswerHelper.BlankMarker;

    /// <summary>The language the sentence is in.</summary>
    public string Language { get; init; } = string.Empty;

    /// <summary>
    /// The sentence with its blank, by the rule every client shares. Null when no blank is possible
    /// (including an empty or whitespace answer), so the caller drops the sentence.
    /// </summary>
    public ClozeSentence? Sentence => ClozeSentence.Of(SentenceText, Translation, Answer, DictionaryForm);

    public string? BlankedSentence => Sentence?.Blanked;
}

/// <summary>What is heard of the sentence: nothing, while its clip is fetched, or the clip.</summary>
public enum NativeClozeSound { None, Loading, Playing }

/// <summary>
/// Phases: Loading, Ready (a sentence; <see cref="Answered"/> after its first answer), Summary (the
/// round is over), Empty (no usable vocabulary or sentences; Go Back), Error (AI generation failed;
/// Go Back), Blocked (owner absent/changed or launch refused). Destination becomes TodaysPlan after Back.
/// </summary>
public sealed record NativeClozeState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    string DisplaySentence = "",
    string Translation = "",
    int Index = 0,
    int Total = 0,
    string InputMode = NativeClozeInputMode.Text,
    ImmutableArray<string> Options = default,
    string TypedAnswer = "",
    NativeMessage? Notice = null,
    string? ErrorKey = null,
    bool HasPendingSync = false,
    int Generation = 0)
{
    /// <summary>The first answer to the sentence on screen, with the whole sentence. Null until it is answered.</summary>
    public ClozeAnswered? Answered { get; init; }

    /// <summary>What stands around the blanks: a blank is between each two of them.</summary>
    public ImmutableArray<string> Around { get; init; } = [];

    /// <summary>A missed typed answer is typed again before going on. It is not an answer: nothing is recorded.</summary>
    public bool MustRetype { get; init; }

    /// <summary>What was typed again is not right either.</summary>
    public bool IsWrongAgain { get; init; }

    /// <summary>When the wait before the next sentence began; null while it waits for Next.</summary>
    public DateTimeOffset? FeedbackStartedAt { get; init; }
    public int AutoAdvanceDurationMs { get; init; }
    public NativeClozeSound Sound { get; init; }
    public ImmutableArray<VocabQuizMark> Marks { get; init; } = [];

    /// <summary>Every sentence of the round that was answered, in order.</summary>
    public ImmutableArray<ClozeAnswered> Results { get; init; } = [];
    public string Language { get; init; } = string.Empty;

    public bool IsGraded => Answered is not null;
    public bool Types => Phase == NativePhase.Ready && (MustRetype || !IsGraded && InputMode == NativeClozeInputMode.Text);
}
