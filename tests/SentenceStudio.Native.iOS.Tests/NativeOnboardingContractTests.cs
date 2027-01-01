using SentenceStudio.Native;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeOnboardingContractTests
{
    [Fact]
    public void LanguageAndPreferenceChoices_KeepOriginalSourceOptions()
    {
        Assert.Equal(
        [
            "English", "Korean", "French", "German", "Spanish",
            "Japanese", "Chinese"
        ], NativeOnboardingOptions.NativeLanguages.ToArray());
        Assert.Equal(
        [
            "Korean", "English", "French", "German", "Spanish",
            "Japanese", "Chinese"
        ], NativeOnboardingOptions.TargetLanguages.ToArray());
        Assert.Equal([5, 10, 15, 20, 30, 45],
            NativeOnboardingOptions.SessionMinutes.ToArray());
        Assert.Equal(["A1", "A2", "B1", "B2", "C1", "C2"],
            NativeOnboardingOptions.CefrLevels.ToArray());
    }
}
