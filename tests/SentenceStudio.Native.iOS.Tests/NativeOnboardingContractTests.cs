using System.Runtime.CompilerServices;
using System.Xml.Linq;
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

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void NativeStepActionsAndFailureStates_UseExistingTranslatedCopy(
        string resourceFile)
    {
        var path = Path.GetFullPath(Path.Combine(HeadPath,
            "../SentenceStudio.Shared/Resources/Strings", resourceFile));
        var strings = XDocument.Load(path).Descendants("data").ToArray();
        foreach (var key in new[]
        {
            "Onboarding_Welcome", "Onboarding_GetStarted",
            "Onboarding_NativeLanguage", "Onboarding_TargetLanguage",
            "Onboarding_YourName", "Onboarding_EnterName",
            "Onboarding_LearningPreferences", "Onboarding_StudyDuration",
            "Onboarding_TargetLevel", "Onboarding_AllSet",
            "Onboarding_CreateStarter", "Onboarding_SkipSetup",
            "Onboarding_Back", "Onboarding_Next", "Nav_Logout",
            "NativeOnboarding_Incomplete", "NativeOnboarding_SaveFailed",
            "NativeOnboarding_StarterFailed"
        })
            Assert.True(strings.Any(data =>
                    data.Attribute("name")?.Value == key
                    && !string.IsNullOrWhiteSpace(data.Element("value")?.Value)),
                $"{resourceFile} lacks {key}");
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!,
        "../../src/SentenceStudio.Native.iOS"));

    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(HeadPath, name));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
