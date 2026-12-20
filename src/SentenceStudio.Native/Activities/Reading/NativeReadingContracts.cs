using SentenceStudio.Shared.Reading;
using System.Collections.Immutable;
using SentenceStudio.Models;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

public static class NativeReadingAccess
{
    public const string Screen = "native.reading.screen";
    public const string Loading = "native.reading.loading";
    public const string Title = "native.reading.title";
    public const string Passage = "native.reading.passage";
    /// <summary>Tappable words are "native.reading.word.{Id}".</summary>
    public const string Word = "native.reading.word";
    public const string AudioBanner = "native.reading.audio.banner";
    public const string AudioStatus = "native.reading.audio.status";
    public const string Notice = "native.reading.notice";
    public const string Error = "native.reading.error";
    public const string Empty = "native.reading.empty";
    public const string GoBack = "native.reading.go-back";
    public const string Back = "native.reading.back";
    public const string Footer = "native.reading.footer";
    public const string Previous = "native.reading.previous";
    public const string PlayPause = "native.reading.play";
    public const string Next = "native.reading.next";
    public const string SentenceCounter = "native.reading.sentence-counter";
    public const string Time = "native.reading.time";
    public const string Speed = "native.reading.speed";
    public const string FontSize = "native.reading.font-size";
    public const string WordPanel = "native.reading.word-panel";
    public const string WordPanelWord = "native.reading.word-panel.word";
    public const string WordPanelDefinition = "native.reading.word-panel.definition";
    public const string WordPanelLookingUp = "native.reading.word-panel.looking-up";
    public const string WordPanelInVocabulary = "native.reading.word-panel.in-vocab";
    public const string WordPanelSave = "native.reading.word-panel.save";
    public const string WordPanelSaving = "native.reading.word-panel.saving";
    public const string WordPanelClose = "native.reading.word-panel.close";
    public const string WordPanelContext = "native.reading.word-panel.context";
    public const string WordPanelContextTranslation = "native.reading.word-panel.context-translation";
    public const string WordPanelHear = "native.reading.word-panel.hear";
    public const string WordPanelStage = "native.reading.word-panel.stage";
    public const string WordPanelHint = "native.reading.word-panel.hint";
    public const string Lookups = "native.reading.lookups";
    /// <summary>Recent lookups are "native.reading.lookup.{position}", newest first.</summary>
    public const string Lookup = "native.reading.lookup";
    public const string Subtitle = "native.reading.subtitle";
    public const string Translations = "native.reading.translations";
    public const string FontSmaller = "native.reading.font-smaller";
    public const string FontLarger = "native.reading.font-larger";
    public const string Player = "native.reading.player";
    public const string UnitCounter = "native.reading.unit-counter";
    public const string Progress = "native.reading.progress";
    public const string Mode = "native.reading.mode";
    public const string AudioPreparing = "native.reading.audio.preparing";
    /// <summary>
    /// A block is "native.reading.block.{Index}"; its parts add ".label" (section title or
    /// speaker), ".play", ".translate" and ".translation".
    /// </summary>
    public const string Block = "native.reading.block";
}

public static class NativeReadingText
{
    public const string Title = "Activity_Reading";
    public const string LoadingPassage = "Reading_LoadingPassage";
    public const string NoContent = "Reading_NoContent";
    public const string LookingUp = "Reading_LookingUpDef";
    public const string InYourVocab = "Reading_InYourVocab";
    public const string RememberThisWord = "Reading_RememberThisWord";
    public const string Saving = "Reading_Saving";
    public const string GoBack = "Common_GoBack";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
    public const string LoadFailed = "NativeActivity_LoadFailed";
    // Source literals in Reading.razor, now localized.
    public const string ResourceNotFound = "Reading_ResourceNotFound";
    public const string NoTranscript = "Reading_NoTranscript";
    public const string AudioInitializing = "Reading_AudioInitializing";
    public const string AudioGenerating = "Reading_AudioGenerating";
    public const string AudioProcessing = "Reading_AudioProcessing";
    public const string AudioLoading = "Reading_AudioLoading";
    public const string AudioFailed = "Reading_AudioFailed";
    public const string AudioError = "Reading_AudioError";
    public const string AudioStillLoading = "Reading_AudioStillLoading";
    public const string NoAudio = "Reading_NoAudio";
    public const string JumpHint = "Reading_JumpHint";
    /// <summary>Accessibility action on each passage word: double tap jumps playback to its sentence.</summary>
    public const string PlayFromSentence = "Reading_PlayFromSentence";
    /// <summary>Format: {0} is the saved word.</summary>
    public const string WordSaved = "Reading_WordSaved";
    public const string CouldNotSaveWord = "Reading_CouldNotSaveWord";
    /// <summary>Format: {0} = resource title. "Remember this word" found it already in the resource.</summary>
    public const string AlreadyInResource = "Lookups_AlreadyPresent";
    public const string ErrorSavingWord = "Reading_ErrorSavingWord";
    public const string TranslationUnavailable = "Reading_TranslationUnavailable";
    public const string Play = "Reading_Play";
    public const string Pause = "Reading_Pause";
    public const string PreviousSentence = "Reading_PreviousSentence";
    public const string NextSentence = "Reading_NextSentence";
    public const string PlaybackSpeed = "Reading_PlaybackSpeed";
    public const string FontSize = "Reading_FontSize";
    public const string Close = "Common_Close";
    public const string AudioPreparing = "Reading_AudioPreparing";
    public const string PreviousLine = "Reading_PreviousLine";
    public const string NextLine = "Reading_NextLine";
    public const string ModeContinuous = "Reading_ModeContinuous";
    public const string ModeLineByLine = "Reading_ModeLineByLine";
    public const string PlaybackMode = "Reading_PlaybackMode";
    public const string Translations = "Reading_Translations";
    public const string ShowTranslation = "Reading_ShowTranslation";
    public const string HideTranslation = "Reading_HideTranslation";
    public const string Translating = "Reading_Translating";
    public const string TextSmaller = "Reading_TextSmaller";
    public const string TextLarger = "Reading_TextLarger";
    /// <summary>Accessibility action on a speaker's name and a paragraph's play mark.</summary>
    public const string PlayFromHere = "Reading_PlayFromHere";
    public const string PanelHintDialogue = "Reading_PanelHintDialogue";
    public const string PanelHintProse = "Reading_PanelHintProse";
    public const string LookedUpThisSession = "Reading_LookedUpThisSession";
    public const string NothingYet = "Reading_NothingYet";
    public const string InThisText = "Reading_InThisText";
    public const string HearIt = "Reading_HearIt";
    public const string CouldNotPlayWord = "Reading_CouldNotPlayWord";
    public const string StageNew = "Reading_StageNew";
    public const string StageLearning = "Reading_StageLearning";
    public const string StageKnown = "Reading_StageKnown";
    /// <summary>Under a line whose translation could not be fetched.</summary>
    public const string LineTranslationUnavailable = "Reading_LineTranslationUnavailable";
    /// <summary>Formats: {0} is a count; the "One" key is the text for exactly one.</summary>
    public const string SceneCount = "Reading_SceneCount";
    public const string SceneCountOne = "Reading_SceneCountOne";
    public const string LineCount = "Reading_LineCount";
    public const string LineCountOne = "Reading_LineCountOne";
    public const string SentenceCount = "Reading_SentenceCount";
    public const string SentenceCountOne = "Reading_SentenceCountOne";
    public const string YourWordCount = "Reading_YourWordCount";
    public const string YourWordCountOne = "Reading_YourWordCountOne";
    /// <summary>Format: {0} = the current line's number, {1} = how many there are (spoken position).</summary>
    public const string UnitPosition = "Reading_UnitPosition";
}

public enum NativeReadingPlaybackMode
{
    Continuous,
    /// <summary>Pauses after each line; Play goes on to the next, Previous says the line again.</summary>
    LineByLine,
}

public enum NativeReadingTranslationStatus
{
    Loading,
    Shown,
    Failed,
}

/// <summary>A block's translation while it is asked for: null on the block means hidden.</summary>
public sealed record NativeReadingTranslation(NativeReadingTranslationStatus Status, string Text = "");

/// <summary>
/// One block of the passage as drawn: a section label, a speaker's line or a paragraph. Its
/// sentences are <see cref="NativeReadingState.Sentences"/> from <paramref name="FirstSentence"/>;
/// its units are what the player steps through.
/// </summary>
public sealed record NativeReadingBlock(
    int Index, ReadingBlockKind Kind, string Label,
    int FirstSentence, int SentenceCount, int FirstUnit, int UnitCount, bool IsQuote,
    NativeReadingTranslation? Translation = null)
{
    public string AccessibilityId => $"{NativeReadingAccess.Block}.{Index}";

    public bool CanTranslate => SentenceCount > 0;
}

/// <summary>A word looked up this visit, for the panel's list.</summary>
public sealed record NativeReadingLookup(string Word, string Definition);

/// <summary>
/// One InteractiveText token. Words are tappable; resource vocabulary words
/// are highlighted (word--vocab) and plan focus words additionally
/// (word--focus-vocab). Non-word tokens (spaces, punctuation) are plain text.
/// </summary>
/// <param name="IsMarker">
/// A section title or a speaker's name, carried as plain text ahead of the sentence it leads so a
/// head that draws <see cref="NativeReadingState.Sentences"/> as one run still shows it. A head
/// that draws <see cref="NativeReadingState.Blocks"/> skips it: the block has the label.
/// </param>
public sealed record NativeReadingToken(
    int Id, int SentenceIndex, string Text, bool IsWord,
    bool IsVocabulary, bool IsFocusVocabulary, string? VocabularyWordId, bool IsMarker = false)
{
    public string AccessibilityId => $"{NativeReadingAccess.Word}.{Id}";
}

public sealed record NativeReadingSentence(int Index, string Text,
    ImmutableArray<NativeReadingToken> Tokens, int BlockIndex = 0, int UnitIndex = 0);

/// <summary>Bottom word-lookup sheet (source offcanvas).</summary>
public sealed record NativeReadingWordPanel(
    string Word,
    string Definition,
    bool IsTranslating,
    bool IsInVocabulary,
    bool IsSaving)
{
    /// <summary>The tapped word in the passage; -1 for a word chosen from the lookups list.</summary>
    public int TokenId { get; init; } = -1;

    /// <summary>"In this text": the sentence the word came from, and its translation when one has been asked for.</summary>
    public string Context { get; init; } = string.Empty;

    public int ContextSentence { get; init; } = -1;

    public string ContextTranslation { get; init; } = string.Empty;

    /// <summary>The learner's stage for a word that is theirs; null otherwise.</summary>
    public VocabularyStage? Stage { get; init; }

    public bool CanHear { get; init; }

    public bool IsSpeaking { get; init; }

    /// <summary>Source: "Remember this word" only for a looked-up, available, unsaved word.</summary>
    public bool CanSave => !IsInVocabulary && !IsTranslating && !IsSaving
        && !string.IsNullOrEmpty(Definition)
        && Definition != NativeReadingPresenter.TranslationUnavailableMarker;
}

/// <summary>
/// Phases: Loading (busy spinner), Ready (passage), Empty (no resource; Go Back),
/// Error ("Resource not found." / "Resource has no transcript." / load failure;
/// Go Back), Blocked (owner absent or changed). Destination becomes TodaysPlan after Back.
/// </summary>
public sealed record NativeReadingState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    string? ResourceTitle = null,
    ImmutableArray<NativeReadingSentence> Sentences = default,
    int CurrentSentenceIndex = -1,
    bool IsGeneratingAudio = false,
    string? AudioStatusKey = null,
    string? AudioStatusDetail = null,
    double AudioProgress = 0,
    bool IsAudioLoaded = false,
    bool IsPlaying = false,
    double CurrentTime = 0,
    double Duration = 0,
    int FontSize = NativeReadingPresenter.DefaultFontSize,
    float PlaybackSpeed = 1.0f,
    NativeReadingWordPanel? WordPanel = null,
    NativeMessage? Notice = null,
    string? ErrorKey = null,
    bool HasPendingSync = false,
    string? PassageLanguageTag = null,
    ImmutableArray<NativeReadingBlock> Blocks = default,
    int CurrentUnitIndex = -1,
    int UnitCount = 0,
    NativeReadingPlaybackMode PlaybackMode = NativeReadingPlaybackMode.Continuous,
    bool AllTranslationsShown = false,
    string TranslationLanguageCode = "EN",
    string? ResourceKind = null,
    int VocabularyWordCount = 0,
    ImmutableArray<NativeReadingLookup> Lookups = default,
    int PositionUnitIndex = -1)
{
    public int SectionCount => Blocks.IsDefault ? 0
        : Blocks.Count(block => block.Kind == ReadingBlockKind.Section);

    public bool HasDialogue => !Blocks.IsDefault
        && Blocks.Any(block => block.Kind == ReadingBlockKind.Dialogue);

    /// <summary>
    /// "4 / 13" by reading unit (a speaker's line, a prose sentence); an em dash before the first.
    /// The count is the player's place (<see cref="PositionUnitIndex"/>): it stays on the line
    /// before while a section title is spoken and no unit is current.
    /// </summary>
    public string UnitCounter => PositionUnitIndex >= 0
        ? $"{PositionUnitIndex + 1} / {UnitCount}"
        : $"— / {UnitCount}";

    /// <summary>How far through the audio, 0 to 1, for the player's track.</summary>
    public double PlaybackFraction => Duration > 0 ? Math.Clamp(CurrentTime / Duration, 0, 1) : 0;

    /// <summary>Audio could not be prepared: the player says so and Play is off.</summary>
    public bool IsAudioUnavailable => !IsAudioLoaded && !IsGeneratingAudio && AudioStatusKey is not null;

    public bool CanStepFontDown => FontSize > NativeReadingPresenter.MinimumFontSize;

    public bool CanStepFontUp => FontSize < NativeReadingPresenter.MaximumFontSize;

    /// <summary>The first word of the current unit: the text scrolls to keep it in view.</summary>
    public string? CurrentUnitAnchorId
    {
        get
        {
            if (CurrentUnitIndex < 0 || Sentences.IsDefault)
                return null;
            foreach (var sentence in Sentences)
                if (sentence.UnitIndex == CurrentUnitIndex)
                    return sentence.Tokens.FirstOrDefault(token => token.IsWord)?.AccessibilityId;
            return null;
        }
    }

    public int SentenceCount => Sentences.IsDefault ? 0 : Sentences.Length;

    /// <summary>Source footer: Prev/Next need loaded audio; Play is enabled while loading so it can say so.</summary>
    public bool CanNavigate => IsAudioLoaded;

    public bool CanTogglePlayback => IsAudioLoaded || IsGeneratingAudio;

    /// <summary>"3 / 12", or the source em dash when no sentence is current.</summary>
    public string SentenceCounter => CurrentSentenceIndex >= 0
        ? $"{CurrentSentenceIndex + 1} / {SentenceCount}"
        : $"— / {SentenceCount}";

    /// <summary>
    /// The first word of the current sentence: auto-scroll keeps it centered
    /// (source scrollIntoView block:center on .sentence--selected).
    /// </summary>
    public string? CurrentSentenceAnchorId =>
        CurrentSentenceIndex >= 0 && CurrentSentenceIndex < SentenceCount
            ? Sentences[CurrentSentenceIndex].Tokens.FirstOrDefault(token => token.IsWord)?.AccessibilityId
            : null;

    public string TimeDisplay =>
        $"{NativeReadingPresenter.FormatTime(CurrentTime)} / {NativeReadingPresenter.FormatTime(Duration)}";
}

/// <summary>
/// Timestamped transcript audio for one owned resource
/// (POST /api/v1/speech/synthesize-timestamped), cached like the source.
/// </summary>
public interface INativeReadingAudioSource
{
    Task<TimestampedAudio?> GetAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken);
}

public sealed class UnavailableNativeReadingAudioSource : INativeReadingAudioSource
{
    public Task<TimestampedAudio?> GetAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken) =>
        Task.FromResult<TimestampedAudio?>(null);
}

/// <summary>Default until a head registers local playback; Reading then reads without audio.</summary>
public sealed class UnavailableNativeAudioPlayerFactory : SentenceStudio.Abstractions.IAudioPlayerFactory
{
    public bool CanPlayLocally => false;

    public SentenceStudio.Abstractions.IUiAudioPlayer? CreatePlayer(Stream audioStream) => null;
}
