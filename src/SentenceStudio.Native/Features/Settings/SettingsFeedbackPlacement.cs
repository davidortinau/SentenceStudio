using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>Where on the Voice and Quiz page a feedback message is drawn.</summary>
internal enum SettingsFeedbackPlace
{
    /// <summary>The top of the first section, above the language and voice pickers.</summary>
    Top,
    /// <summary>Directly under the prompt language control, before its help line.</summary>
    Direction,
    /// <summary>Directly under the autoplay, mnemonics and hide-choices switches.</summary>
    Toggles,
    /// <summary>Directly under the modality switches, before their help line.</summary>
    Modalities,
    /// <summary>Under Save Preferences, beside the duration slider and the button.</summary>
    Save,
}

internal static class SettingsFeedbackPlacement
{
    /// <summary>
    /// The message about a store is drawn in the section of the control that started it, so the
    /// learner sees it where they are, not at the page's far end (issue 615). Null when the
    /// edit changed nothing (a retry): the message stays where the last one was.
    /// </summary>
    internal static SettingsFeedbackPlace? ForEdit(QuizSettingsDraft before, QuizSettingsDraft after)
    {
        if (before == after)
            return null;
        if (before.TextPrompt != after.TextPrompt || before.AudioPrompt != after.AudioPrompt
            || before.PhotoPrompt != after.PhotoPrompt)
            return SettingsFeedbackPlace.Modalities;
        if (before.AutoAdvanceSeconds != after.AutoAdvanceSeconds)
            return SettingsFeedbackPlace.Save;
        if (before.Direction != after.Direction)
            return SettingsFeedbackPlace.Direction;
        if (before.AutoplayAudio != after.AutoplayAudio || before.ShowMnemonics != after.ShowMnemonics
            || before.HideChoices != after.HideChoices
            || before.HideReferenceTranslations != after.HideReferenceTranslations
            || before.HideChoicesRevealDelayMs != after.HideChoicesRevealDelayMs)
            return SettingsFeedbackPlace.Toggles;
        return SettingsFeedbackPlace.Top;
    }

    /// <summary>The section of a quiz setting's control, by the setting's name: where its reset says what happened.</summary>
    internal static SettingsFeedbackPlace ForSetting(string name) => name switch
    {
        LearnerSettings.QuizPromptText or LearnerSettings.QuizPromptAudio or LearnerSettings.QuizPromptPhoto =>
            SettingsFeedbackPlace.Modalities,
        LearnerSettings.QuizAdvanceMs => SettingsFeedbackPlace.Save,
        LearnerSettings.QuizDirection => SettingsFeedbackPlace.Direction,
        LearnerSettings.Voice => SettingsFeedbackPlace.Top,
        _ => SettingsFeedbackPlace.Toggles,
    };
}
