using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// What the quiz reads on this device (<see cref="NativeQuizSettings"/>) after the one writer
/// of the device's preferences stored a setting (DeviceStudySettings).
/// </summary>
public sealed class NativeQuizSettingsTests
{
    private const string A = NativeSliceFixture.UserA;

    [Fact]
    public async Task ExistingPreferenceKeys_HoldMixedAudioPhotoAndTenSecondDurationAcrossRestart()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(A);
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var first = settings.Read(A);
        Assert.NotNull(first);
        Assert.Equal("TargetToNative", first.Direction);
        Assert.True(first.UseTextPrompt);
        Assert.False(first.UsePhotoPrompt);
        Assert.Equal(2000, first.AutoAdvanceDurationMs);

        foreach (var (name, value) in new[]
                 {
                     (LearnerSettings.QuizDirection, "Mixed"),
                     (LearnerSettings.QuizAutoplayWord, LearnerSettings.No),
                     (LearnerSettings.QuizMnemonic, LearnerSettings.No),
                     (LearnerSettings.QuizPromptAudio, LearnerSettings.Yes),
                     (LearnerSettings.QuizPromptPhoto, LearnerSettings.Yes),
                     (LearnerSettings.QuizPromptText, LearnerSettings.No),
                     (LearnerSettings.QuizAdvanceMs, "10000"),
                 })
            Assert.True(await fixture.StudySettings.SetAsync(A, null, name, value), name);
        Assert.True(await fixture.StudySettings.SetVoiceAsync(A, "English", "voice-for-english"));

        var saved = settings.Read(A, "English");
        Assert.NotNull(saved);
        Assert.Equal("Mixed", saved.Direction);
        Assert.False(saved.AutoPlayAudio);
        Assert.False(saved.ShowMnemonics);
        Assert.False(saved.UseTextPrompt);
        Assert.True(saved.UseAudioPrompt);
        Assert.True(saved.UsePhotoPrompt);
        Assert.Equal(10000, saved.AutoAdvanceDurationMs);
        Assert.Equal("voice-for-english", saved.VoiceId);
        fixture.Restart();
        fixture.Activate(A);
        var restored = fixture.Provider.GetRequiredService<NativeQuizSettings>().Read(A, "English");
        Assert.Equal(saved, restored);
    }

    [Fact]
    public async Task MissingOwnerOrInvalidValues_CannotChangeSavedSettings()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(A);
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var before = settings.Read(A)!;

        // No profile on this device, and no owner at all.
        Assert.False(await fixture.StudySettings.SetAsync(
            NativeSliceFixture.UserB, null, LearnerSettings.QuizDirection, "Mixed"));
        Assert.False(await fixture.StudySettings.SetAsync(null, null, LearnerSettings.QuizDirection, "Mixed"));
        Assert.Null(settings.Read(NativeSliceFixture.UserB));
        Assert.False(await fixture.StudySettings.SetAsync(A, null, LearnerSettings.QuizDirection, "unrecognized"));
        Assert.False(await fixture.StudySettings.SetAsync(A, null, LearnerSettings.QuizAdvanceMs, "10999"));
        Assert.Equal(before, settings.Read(A));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(999)]
    [InlineData(1001)]
    [InlineData(5050)]
    [InlineData(10001)]
    [InlineData(int.MaxValue)]
    public async Task InvalidTiming_DoesNotReplaceTheStoredDuration(int milliseconds)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(A);
        fixture.Activate(A);
        Assert.True(await fixture.StudySettings.SetAsync(A, null, LearnerSettings.QuizAdvanceMs, "7500"));

        Assert.False(await fixture.StudySettings.SetAsync(
            A, null, LearnerSettings.QuizAdvanceMs, milliseconds.ToString(CultureInfo.InvariantCulture)));

        Assert.Equal(7500, fixture.QuizPreferences.AutoAdvanceDuration);
        Assert.Equal(7500, fixture.Provider.GetRequiredService<NativeQuizSettings>().Read(A)!.AutoAdvanceDurationMs);
    }

    [Fact]
    public async Task EveryDisabledModality_FallsBackToSourceWrittenPrompt()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(A);
        fixture.Activate(A);
        Assert.True(await fixture.StudySettings.SetAsync(A, null, LearnerSettings.QuizPromptAudio, LearnerSettings.No));
        Assert.True(await fixture.StudySettings.SetAsync(A, null, LearnerSettings.QuizPromptText, LearnerSettings.No));

        var saved = fixture.Provider.GetRequiredService<NativeQuizSettings>().Read(A)!;
        Assert.True(saved.UseTextPrompt);
        Assert.False(saved.UseAudioPrompt);
        Assert.False(saved.UsePhotoPrompt);
    }
}
