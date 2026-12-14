using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// The Voice and Quiz settings belong to the signed-in learner: one learner's change must not
/// reach another learner on the same server, and each value survives a restart.
/// </summary>
public sealed class WebPreferencesServiceOwnerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ss-webprefs-" + Guid.NewGuid().ToString("N"));
    private readonly CircuitUserStateAccessor _circuit = new();

    private string StoragePath => Path.Combine(_directory, "prefs.json");

    public void Dispose()
    {
        _circuit.Current = null;
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private WebPreferencesService CreateService() =>
        new(StoragePath, new HttpContextAccessor(), _circuit, NullLogger<WebPreferencesService>.Instance);

    private void SignInAs(string? profileId) =>
        _circuit.Current = new CircuitUserState("identity-" + profileId, profileId);

    [Theory]
    [InlineData("vocab_quiz_autoplay_vocab", true, false)]
    [InlineData("global_speech_voice_id", "voice-a", "voice-b")]
    [InlineData("speech_voice_Korean", "voice-a", "voice-b")]
    [InlineData("DashboardMode", "ChooseOwn", "TodaysPlan")]
    [InlineData("diary_editor_font_size", 24, 16)]
    [InlineData("diary_prompt_collapsed", true, false)]
    [InlineData("ReadingActivity_FontSize", 28.0, 20.0)]
    [InlineData("ReadingActivity_PlaybackSpeed", 1.5f, 1.0f)]
    [InlineData("ReadingActivity_HasShownJumpHint", true, false)]
    public void LearnerSetting_ChangedByOneLearner_IsNotSeenByAnother<T>(string key, T first, T second)
    {
        var service = CreateService();
        SignInAs("learner-1");
        service.Set(key, first);

        SignInAs("learner-2");
        service.Get(key, second).Should().Be(second, "learner 2 never set it");
        service.Set(key, second);

        SignInAs("learner-1");
        service.Get(key, second).Should().Be(first);
        SignInAs("learner-2");
        service.Get(key, first).Should().Be(second);
    }

    [Fact]
    public void LearnerSetting_SurvivesRecreatingTheService_ForEachLearner()
    {
        var before = CreateService();
        SignInAs("learner-1");
        before.Set("speech_voice_Korean", "voice-a");
        SignInAs("learner-2");
        before.Set("speech_voice_Korean", "voice-b");

        var after = CreateService();
        SignInAs("learner-1");
        after.Get("speech_voice_Korean", "").Should().Be("voice-a");
        SignInAs("learner-2");
        after.Get("speech_voice_Korean", "").Should().Be("voice-b");
    }

    [Fact]
    public void LearnerSetting_WithNoOwner_ReadsTheDefaultAndWritesNothing()
    {
        var service = CreateService();
        SignInAs("learner-1");
        service.Set("vocab_quiz_autoplay_vocab", true);

        SignInAs(null);
        service.Get("vocab_quiz_autoplay_vocab", false).Should().BeFalse();
        service.Set("vocab_quiz_autoplay_vocab", true);
        service.Set("global_speech_voice_id", "stray");

        var after = CreateService();
        SignInAs("learner-3");
        after.Get("vocab_quiz_autoplay_vocab", false).Should().BeFalse();
        after.Get("global_speech_voice_id", "default").Should().Be("default");
        SignInAs(null);
        after.Get("global_speech_voice_id", "default").Should().Be("default");
    }

    [Fact]
    public void Remove_OfALearnerSetting_OnlyAffectsTheCurrentLearner()
    {
        var service = CreateService();
        SignInAs("learner-1");
        service.Set("speech_voice_Korean", "voice-a");
        SignInAs("learner-2");
        service.Set("speech_voice_Korean", "voice-b");

        service.Remove("speech_voice_Korean");

        service.Get("speech_voice_Korean", "gone").Should().Be("gone");
        SignInAs("learner-1");
        service.Get("speech_voice_Korean", "gone").Should().Be("voice-a");
    }

    [Fact]
    public void AppWideSetting_StillWorksWithNoOwner()
    {
        var service = CreateService();
        SignInAs(null);
        service.Set("last_seen_version", "1.2");

        CreateService().Get("last_seen_version", "").Should().Be("1.2");
    }
}
