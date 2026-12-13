using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Tests;

public sealed class SettingsFeedbackPlacementTests
{
    private static readonly QuizSettingsDraft Draft = new(
        "Mixed", true, true, true, false, false, 4, "Korean", "voice", []);

    [Fact]
    public void ForEdit_PlacesTheMessageInTheSectionOfTheChangedControl()
    {
        Assert.Equal(SettingsFeedbackPlace.Modalities,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { AudioPrompt = true }));
        Assert.Equal(SettingsFeedbackPlace.Modalities,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { TextPrompt = false }));
        Assert.Equal(SettingsFeedbackPlace.Save,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { AutoAdvanceSeconds = 6 }));
        Assert.Equal(SettingsFeedbackPlace.Toggles,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { AutoplayAudio = false }));
        Assert.Equal(SettingsFeedbackPlace.Toggles,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { ShowMnemonics = !Draft.ShowMnemonics }));
        Assert.Equal(SettingsFeedbackPlace.Toggles,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { HideChoices = !Draft.HideChoices }));
        Assert.Equal(SettingsFeedbackPlace.Direction,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { Direction = "TargetToNative" }));
        Assert.Equal(SettingsFeedbackPlace.Top,
            SettingsFeedbackPlacement.ForEdit(Draft, Draft with { VoiceId = "other" }));
    }

    [Fact]
    public void ForEdit_OfAnEditThatChangedNothingKeepsTheLastPlace() =>
        Assert.Null(SettingsFeedbackPlacement.ForEdit(Draft, Draft));
}
