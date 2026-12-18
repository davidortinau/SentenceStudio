using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Contracts.Theme;
using System.Collections.Immutable;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>
/// What the Voice and Quiz page shows: the quiz settings in effect for the scope the learner is
/// looking at, and the voice of one language with the voices offered for it.
/// </summary>
internal sealed record QuizSettingsDraft(
    string Direction,
    bool AutoplayAudio,
    bool ShowMnemonics,
    bool TextPrompt,
    bool AudioPrompt,
    bool PhotoPrompt,
    double AutoAdvanceSeconds,
    string VoiceLanguage,
    string VoiceId,
    ImmutableArray<NativeQuizVoiceOption> VoiceOptions)
{
    internal bool HideChoices { get; init; }
    internal int HideChoicesRevealDelayMs { get; init; }
    internal bool HideReferenceTranslations { get; init; }

    internal static QuizSettingsDraft FromState(NativeQuizSettingsState state) =>
        new(state.Direction,
            state.AutoPlayAudio,
            state.ShowMnemonics,
            state.UseTextPrompt,
            state.UseAudioPrompt,
            state.UsePhotoPrompt,
            state.AutoAdvanceDurationMs / 1000d,
            state.VoiceLanguage,
            state.VoiceId,
            state.VoiceOptions) 
        {
            HideChoices = state.HideChoicesUntilRevealed,
            HideChoicesRevealDelayMs = state.HideChoicesRevealDelayMs,
            HideReferenceTranslations = state.HideReferenceTranslationsUntilTapped
        };

    /// <summary>The page for the quiz settings in effect and one language's voice.</summary>
    internal static QuizSettingsDraft From(
        LearnerQuizSettings quiz, string voiceLanguage, string voiceId,
        ImmutableArray<NativeQuizVoiceOption> voiceOptions) =>
        new(quiz.Direction, quiz.AutoplayWord, quiz.ShowMnemonic,
            quiz.PromptText, quiz.PromptAudio, quiz.PromptPhoto,
            quiz.AdvanceMs / 1000d, voiceLanguage, voiceId, voiceOptions)
        {
            HideChoices = quiz.ChoicesHidden,
            HideChoicesRevealDelayMs = quiz.ChoicesRevealMs,
            HideReferenceTranslations = quiz.ReferenceTranslationsHidden
        };

    /// <summary>The quiz settings the page shows, as rows store them.</summary>
    internal LearnerQuizSettings ToQuiz() =>
        new(Direction, AutoplayAudio, ShowMnemonics, (int)Math.Round(AutoAdvanceSeconds * 1000),
            TextPrompt, AudioPrompt, PhotoPrompt,
            HideChoices, HideChoicesRevealDelayMs, HideReferenceTranslations);

    internal QuizSettingsDraft WithValidModalities() =>
        TextPrompt || AudioPrompt || PhotoPrompt
            ? this : this with { TextPrompt = true };

    internal static double SnapDuration(double seconds) =>
        Math.Clamp(Math.Round(seconds * 2, MidpointRounding.AwayFromZero) / 2,
            1, 10);
}

internal static class SettingsInput
{
    internal static double SnapFontScale(double scale) =>
        Math.Clamp(Math.Round(scale * 20, MidpointRounding.AwayFromZero) / 20,
            AppearanceSelection.MinFontScale, AppearanceSelection.MaxFontScale);
}
