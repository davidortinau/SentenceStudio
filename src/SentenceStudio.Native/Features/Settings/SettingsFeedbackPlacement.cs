namespace SentenceStudio.Native.Features.Settings;

/// <summary>Where on the Voice and Quiz page a feedback message is drawn.</summary>
internal enum SettingsFeedbackPlace
{
    /// <summary>The first section, with the voice, prompt language, autoplay and mnemonics.</summary>
    Top,
    /// <summary>Under the modality switches.</summary>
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
        return SettingsFeedbackPlace.Top;
    }
}
