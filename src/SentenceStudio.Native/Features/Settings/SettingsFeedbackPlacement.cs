namespace SentenceStudio.Native.Features.Settings;

/// <summary>Where on the Voice and Quiz page a feedback message is drawn.</summary>
internal enum SettingsFeedbackPlace
{
    /// <summary>Top of the page, where the first controls are: a store that did not take.</summary>
    Top,
    /// <summary>Under the modalities, beside the switch the learner flipped.</summary>
    Modalities,
    /// <summary>Under Save Preferences, which the learner just pressed.</summary>
    Save,
}

internal static class SettingsFeedbackPlacement
{
    /// <summary>
    /// A setting is stored as it is changed, so the message about it must be seen from the control
    /// that was changed, not only at the page's end below Save Preferences (issue 615).
    /// </summary>
    internal static SettingsFeedbackPlace For(string feedbackKey) => feedbackKey switch
    {
        "Settings_ModalityRequired" => SettingsFeedbackPlace.Modalities,
        "Settings_PreferencesSaved" => SettingsFeedbackPlace.Save,
        _ => SettingsFeedbackPlace.Top,
    };

    internal static bool IsAt(string? feedbackKey, SettingsFeedbackPlace place) =>
        feedbackKey is not null && For(feedbackKey) == place;
}
