using System.Runtime.CompilerServices;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeAppearanceSettingsContractTests
{

    [Theory]
    [InlineData(0.85, 0.85)]
    [InlineData(1.024, 1.0)]
    [InlineData(1.026, 1.05)]
    [InlineData(1.501, 1.5)]
    public void SettingsSlider_SnapsToSourceFivePercentSteps(
        double input, double expected) =>
        Assert.Equal(expected,
            SettingsInput.SnapFontScale(input), 3);

    [Theory]
    [InlineData(0.2, 1.0)]
    [InlineData(1.24, 1.0)]
    [InlineData(1.26, 1.5)]
    [InlineData(10.8, 10.0)]
    public void QuizDuration_SnapsToSourceHalfSecondSteps(
        double input, double expected) =>
        Assert.Equal(expected, QuizSettingsDraft.SnapDuration(input), 3);

    [Fact]
    public void InvalidAllOffPromptPreferences_FallBackToTextWithoutRemovingAudioPhotoChoice()
    {
        var allOff = new QuizSettingsDraft(
            "Mixed", true, true, false, false, false, 2,
            "Korean", "voice-id", []);
        var valid = allOff.WithValidModalities();

        Assert.True(valid.TextPrompt);
        Assert.False(valid.AudioPrompt);
        Assert.False(valid.PhotoPrompt);
        Assert.Equal("Mixed", valid.Direction);
        Assert.Equal(2, valid.AutoAdvanceSeconds);
        Assert.Equal("Korean", valid.VoiceLanguage);
        Assert.Equal("voice-id", valid.VoiceId);
        // As the settings' rows store them.
        Assert.Equal(LearnerSettings.Yes, valid.ToQuiz().Stored(LearnerSettings.QuizPromptText));
        Assert.Equal(LearnerSettings.No, valid.ToQuiz().Stored(LearnerSettings.QuizPromptAudio));
        Assert.Equal("2000", valid.ToQuiz().Stored(LearnerSettings.QuizAdvanceMs));
    }

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(
            Path.GetFullPath(Path.Combine(
                Path.GetDirectoryName(
                    CallerFilePath())!, "..", "..", "src",
                "SentenceStudio.Native.iOS")),
            file));

    private static string CallerFilePath(
        [CallerFilePath] string path = "") => path;
}
