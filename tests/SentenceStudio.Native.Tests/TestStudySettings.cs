using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>The device's quiz and voice settings over a test's own repository and preferences.</summary>
internal static class TestStudySettings
{
    internal static DeviceStudySettings Create(
        UserProfileRepository repository, IPreferencesService? preferences = null)
    {
        preferences ??= new NativeSliceFixture.ScratchPreferences();
        var voices = new SpeechVoicePreferences(NullLogger<SpeechVoicePreferences>.Instance, preferences);
        return new DeviceStudySettings(repository,
            new VocabularyQuizPreferences(NullLogger<VocabularyQuizPreferences>.Instance, voices, preferences),
            voices, preferences, NullLogger<DeviceStudySettings>.Instance);
    }
}
