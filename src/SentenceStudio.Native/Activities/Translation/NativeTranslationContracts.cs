using System.Collections.Immutable;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public static class NativeTranslationAccess
{
    public const string Screen = "native.translation.screen";
    public const string Loading = "native.translation.loading";
    public const string Intro = "native.translation.intro";
    public const string IntroResource = "native.translation.intro.resource";
    public const string IntroVocabulary = "native.translation.intro.vocabulary";
    public const string IntroGrammar = "native.translation.intro.grammar";
    public const string Start = "native.translation.start";
    public const string Subject = "native.translation.subject";
    public const string Action = "native.translation.action";
    public const string Title = "native.translation.title";
    public const string Progress = "native.translation.progress";
    public const string Instruction = "native.translation.instruction";
    public const string Prompt = "native.translation.prompt";
    /// <summary>The word tiles are "native.translation.block.{index}".</summary>
    public const string Blocks = "native.translation.blocks";
    public const string Block = "native.translation.block";
    public const string Answer = "native.translation.answer";
    public const string ModeToggle = "native.translation.mode";
    public const string Grade = "native.translation.grade";
    public const string Skip = "native.translation.skip";
    public const string Next = "native.translation.next";
    /// <summary>The feedback on a sentence, with ".title", ".reason", ".scores" and its lines' ids as suffixes.</summary>
    public const string Feedback = "native.translation.feedback";
    public const string SaveToWords = "native.translation.feedback.save";
    public const string Notice = "native.translation.notice";
    /// <summary>The finish; its sentences are "native.translation.summary.{group}.{index}".</summary>
    public const string Summary = "native.translation.summary";
    /// <summary>Summary "Get fresh sentences" (loads a new set); the id predates the Repeat button.</summary>
    public const string Continue = "native.translation.continue";
    public const string Repeat = "native.translation.repeat";
    public const string Done = "native.translation.done";
    public const string Empty = "native.translation.empty";
    public const string EmptyBack = "native.translation.empty.back";
    public const string Error = "native.translation.error";
    public const string Back = "native.translation.back";
}

public static class NativeTranslationText
{
    public const string Title = "Activity_Translate";
    public const string Loading = "Translation_LoadingSentences";
    public const string IntroResource = "Translation_Intro_Resource";
    public const string Start = "Translation_Intro_Start";
    public const string NoSentences = "Translation_NoSentences";
    public const string SavedToWords = "Translation_SavedToWords";
    public const string SaveToWordsFailed = "Translation_SaveToWordsFailed";
    public const string GoBack = "Common_GoBack";
    public const string NoSentencesReturned = "Translation_NoSentencesReturned";
    public const string GradeFailed = "Translation_GradeFailed";
    public const string SaveFailed = "Translation_SaveFailed";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
    public const string LoadFailed = "NativeActivity_LoadFailed";
}

public sealed record NativeTranslationIntroWord(string Target, string Native);

/// <summary>Where "Save to words" stands for the graded sentence on screen.</summary>
public enum NativeTranslationSave { Available, Saving, Saved }

/// <summary>One of the sentence's words, to tap onto the line. Tapped again it takes its word back out.</summary>
public sealed record NativeTranslationTile(int Index, string Text, bool Used)
{
    public string AccessibilityId => $"{NativeTranslationAccess.Block}.{Index}";
}

/// <summary>
/// Phases: Loading (spinner), Ready (the start when <see cref="ShowIntro"/>, else
/// a sentence to translate or its feedback), Summary, Empty ("no sentences" + Go Back), Error
/// (load failure + Go Back), Blocked (owner absent/changed or launch refused).
/// Destination becomes TodaysPlan after Back/Done.
/// </summary>
public sealed record NativeTranslationState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    bool ShowIntro = false,
    string IntroResourceTitle = "",
    ImmutableArray<NativeTranslationIntroWord> IntroVocabulary = default,
    ImmutableArray<string> IntroGrammar = default,
    int Index = 0,
    int Count = 0,
    string Prompt = "",
    string TargetLanguage = "",
    bool BlocksMode = false,
    ImmutableArray<string> Blocks = default,
    ImmutableArray<int> TappedBlocks = default,
    string Input = "",
    bool IsGrading = false,
    bool GradeFailed = false,
    WrittenSentence? Feedback = null,
    ImmutableArray<WrittenSentence?> Written = default,
    NativeMessage? Notice = null,
    string? ErrorKey = null,
    bool HasPendingSync = false,
    int SaveableWordCount = 0,
    NativeTranslationSave Save = NativeTranslationSave.Available)
{
    /// <summary>The "Save to words" button: a graded sentence that uses at least one of the learner's words.</summary>
    public bool CanSaveToWords => Feedback is not null && SaveableWordCount > 0 && !IsGrading
        && Save == NativeTranslationSave.Available;
    public bool IsSavedToWords => Feedback is not null && Save == NativeTranslationSave.Saved;
    public bool ShowsSaveToWords => Feedback is not null && SaveableWordCount > 0;

    /// <summary>A sentence is being translated; otherwise its feedback, the start or the finish is on screen.</summary>
    public bool IsWriting => Phase == NativePhase.Ready && !ShowIntro && Feedback is null;

    public bool CanGrade => IsWriting && !IsGrading && !string.IsNullOrWhiteSpace(Input);

    /// <summary>The way past a sentence that will not come, or that cannot be checked right now.</summary>
    public bool CanSkip => IsWriting && !IsGrading && (GradeFailed || string.IsNullOrWhiteSpace(Input));

    public bool ShowsBlocks => IsWriting && BlocksMode && !Blocks.IsDefaultOrEmpty;

    public ImmutableArray<NativeTranslationTile> Tiles
    {
        get
        {
            if (Blocks.IsDefaultOrEmpty)
                return [];
            var used = TranslationTiles.Used(Blocks, Input, TappedBlocks.IsDefault ? [] : TappedBlocks);
            return [.. Blocks.Select((text, index) => new NativeTranslationTile(index, text, used[index]))];
        }
    }

    /// <summary>The sentences that were graded, in their order. A skipped one is not among them.</summary>
    public ImmutableArray<WrittenSentence> Sentences => Written.IsDefault ? [] : [.. Written.OfType<WrittenSentence>()];

    public ImmutableArray<VocabQuizMark> Marks =>
        TranslationText.Marks(Count, Index, at => !Written.IsDefault && at < Written.Length && Written[at] is not null);
}

/// <summary>
/// AI for Translation, always bound to the launch owner: sentence generation
/// on the source default (Fast) tier and grading on the Reasoning tier with
/// effort "minimal" (TeacherService.GradeTranslation).
/// </summary>
public interface INativeTranslationAi
{
    Task<TranslationResponse?> GenerateAsync(
        string owner, string renderedPrompt, CancellationToken cancellationToken);

    Task<GradeResponse?> GradeAsync(
        string owner, string renderedPrompt, CancellationToken cancellationToken);
}
