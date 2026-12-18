using System.Runtime.CompilerServices;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The profile choices have one definition (<see cref="LearnerProfileOptions"/>) that the web
/// Profile and Onboarding pages, native onboarding/profile and PUT /api/v1/profile/me read,
/// so a choice added in one place cannot be refused by another.
/// </summary>
public sealed class LearnerProfileOptionsTests
{
    [Fact]
    public void NativePickersReadTheSharedDefinition()
    {
        Assert.Equal(LearnerProfileOptions.Languages, NativeOnboardingOptions.NativeLanguages);
        Assert.Equal(LearnerProfileOptions.TargetLanguages, NativeOnboardingOptions.TargetLanguages);
        Assert.Equal(LearnerProfileOptions.DisplayLanguages, NativeOnboardingOptions.DisplayLanguages);
        Assert.Equal(LearnerProfileOptions.SessionMinutes, NativeOnboardingOptions.SessionMinutes);
        Assert.Equal(LearnerProfileOptions.CefrLevels, NativeOnboardingOptions.CefrLevels);
        Assert.Equal(LearnerProfileOptions.Languages.Order(), LearnerProfileOptions.TargetLanguages.Order());
        Assert.Equal("Korean", LearnerProfileOptions.TargetLanguages[0]);
    }

    [Theory]
    [InlineData(0, "", "", "", false, true)]
    [InlineData(1, "", "", "", false, false)]
    [InlineData(1, "", "English", "", false, true)]
    [InlineData(2, "", "English", "", false, false)]
    [InlineData(2, "", "English", "Korean", false, true)]
    [InlineData(3, " ", "English", "Korean", false, false)]
    [InlineData(3, "Min", "English", "Korean", false, true)]
    [InlineData(4, "Min", "English", "Korean", false, true)]
    [InlineData(4, "Min", "English", "Korean", true, false)]
    [InlineData(3, "Min", "English", "Korean", true, false)]
    public void OnboardingNext_NeedsTheStepsChoiceAndNeverRunsWhileBusy(
        int step, string name, string native, string target, bool busy, bool expected) =>
        Assert.Equal(expected, NativeOnboardingOptions.CanGoNext(step,
            new NativeOnboardingDraft(name, native, target), busy));

    [Theory]
    [InlineData("src/SentenceStudio.UI/Pages/Profile.razor")]
    [InlineData("src/SentenceStudio.UI/Pages/Onboarding.razor")]
    [InlineData("src/SentenceStudio.Api/ProfileEndpoints.cs")]
    [InlineData("src/SentenceStudio.Native/NativeSliceContracts.cs")]
    public void NoOtherCopyOfTheChoices(string path)
    {
        var source = Read(path);
        Assert.Contains("LearnerProfileOptions.", source);
        Assert.DoesNotContain("\"Japanese\", \"Chinese\"", source);
        Assert.DoesNotContain("5, 10, 15, 20, 30, 45", source);
        Assert.DoesNotContain("\"A1\", \"A2\", \"B1\"", source);
    }

    [Theory]
    [InlineData("Korean", "Korean", true)]     // listed
    [InlineData("Italian", "Italian", true)]   // unchanged, outside the list
    [InlineData("korean", "korean", true)]     // unchanged, other casing
    [InlineData("Italian", "Korean", false)]   // changed to an unlisted value
    [InlineData("korean", "Korean", false)]    // changed casing is a change
    [InlineData("", "", false)]                // empty is never a value
    [InlineData(null, null, false)]
    public void ListFieldRule(string? submitted, string? stored, bool accepted) =>
        Assert.Equal(accepted,
            LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.Languages, submitted, stored));

    [Theory]
    [InlineData("English", "Korean", "en")]   // a fixed choice ignores the target
    [InlineData("Korean", "German", "ko")]
    [InlineData("Target", "Korean", "ko")]    // same as target, translated
    [InlineData("Target", " Korean ", "ko")]
    [InlineData("Target", "German", "en")]    // same as target, no translation
    [InlineData("Target", "Japanese", "en")]
    [InlineData("Target", "English", "en")]
    [InlineData("Target", null, "en")]
    [InlineData("French", "Korean", "en")]    // unknown display language
    [InlineData(null, "Korean", "en")]
    [InlineData("", "Korean", "en")]
    public void DisplayCulture_FollowsTheChoiceOrTheTarget(
        string? display, string? target, string culture)
    {
        Assert.Equal(culture, LearnerProfileOptions.DisplayCultureFor(display, target));
        Assert.Equal(culture, new SentenceStudio.Shared.Models.UserProfile
        {
            DisplayLanguage = display, TargetLanguage = target
        }.DisplayCulture);
    }

    [Fact]
    public void EveryInterfaceCultureHasAResourceFile()
    {
        foreach (var culture in LearnerProfileOptions.InterfaceCultures.Values)
        {
            var file = culture == LearnerProfileOptions.DefaultInterfaceCulture
                ? "AppResources.resx" : $"AppResources.{culture}.resx";
            Assert.Contains("LanguageSettings_AppLanguageStudied",
                Read($"src/SentenceStudio.Shared/Resources/Strings/{file}"));
        }
    }

    [Theory]
    [InlineData("English", "Korean", true)]   // old values unchanged
    [InlineData("Korean", "English", true)]
    [InlineData("Target", "English", true)]   // the new choice
    [InlineData("target", "English", false)]  // changed casing is a change
    [InlineData("Japanese", "English", false)]
    [InlineData("Japanese", "Japanese", true)] // unchanged, outside the list
    public void DisplayLanguageRule(string submitted, string stored, bool accepted) =>
        Assert.Equal(accepted,
            LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.DisplayLanguages, submitted, stored));

    /// <summary>
    /// The app language, the session length and the level are Settings by language
    /// (docs/settings-by-language.md): on each native head they are drawn from the shared view
    /// (iOS: the Languages page), and the Profile page has no control for them. The iOS Profile
    /// page has no Target Language either: the Study page's language switch chooses it.
    /// </summary>
    [Theory]
    [InlineData("src/SentenceStudio.Native.iOS/Views/Settings/SettingsPagesComponents.cs")]
    [InlineData("src/SentenceStudio.Native.Android/AndroidSliceShell.Profile.Compose.cs")]
    public void NoNativeProfilePageHasAControlForASettingByLanguage(string path)
    {
        var profile = Read(path);
        foreach (var gone in new[]
        {
            "Profile_DisplayLanguage", "Profile_SessionDuration", "Profile_TargetCEFRLevel",
            "native.profile.language.display", "native.profile.minutes", "native.profile.level",
            "SetDisplayLanguage", "SetSessionMinutes", "SetTargetCefrLevel",
        })
            Assert.DoesNotContain(gone, profile);
        Assert.Contains("native.profile.language.native", profile);
        if (path.Contains("Native.iOS", StringComparison.Ordinal))
        {
            foreach (var gone in new[] { "native.profile.language.target", "SetTargetLanguage", "Profile_TargetLanguage",
                         "native.profile.languages", "Profile_LanguageSettings" })
                Assert.DoesNotContain(gone, profile);
            // Native Language is in Personal Information, after the email rows.
            var personal = profile[profile.IndexOf("new Section(\"native.profile.personal\")", StringComparison.Ordinal)..];
            personal = personal[..personal.IndexOf("new Section(", 20, StringComparison.Ordinal)];
            Assert.True(personal.IndexOf("native.profile.email.readonly", StringComparison.Ordinal)
                < personal.IndexOf("native.profile.language.native", StringComparison.Ordinal));
        }
        else
            Assert.Contains("native.profile.language.target", profile);
    }

    [Fact]
    public void EveryNativeSettingsListDrawsTheSharedSettingsByLanguage()
    {
        Assert.Contains("LanguageSettingsView.From(overview, state.Scope, text)",
            Read("src/SentenceStudio.Native.iOS/Views/Settings/LanguageSettingsSections.cs"));
        // iOS: on the Languages page, not in the Settings list.
        Assert.Contains("Children = LanguageSettingsSections.Build(controller),",
            Read("src/SentenceStudio.Native.iOS/Views/Settings/LanguageSettingsSections.cs"));
        var list = Read("src/SentenceStudio.Native.iOS/App/AppRootComponent.cs");
        Assert.DoesNotContain("LanguageSettingsSections.Build(", list);
        Assert.Contains("NavRow(\"native.settings.row.languages\"", list);
        Assert.Contains("LanguageSettingsView.From(overview, state.Scope, Localize)",
            Read("src/SentenceStudio.Native.Android/AndroidSliceShell.LanguageSettings.Compose.cs"));
        Assert.Contains("foreach (var card in LanguageSettingsCards(palette))",
            Read("src/SentenceStudio.Native.Android/AndroidSliceShell.SettingsPages.Compose.cs"));
    }

    [Theory]
    [InlineData(15, 20, true)]
    [InlineData(25, 25, true)]
    [InlineData(25, 20, false)]
    [InlineData(0, 0, false)]
    public void SessionMinutesRule(int submitted, int stored, bool accepted) =>
        Assert.Equal(accepted, LearnerProfileOptions.IsAcceptableSessionMinutes(submitted, stored));

    private static string Read(string repositoryPath, [CallerFilePath] string testFile = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile)!, "..", ".."));
        return File.ReadAllText(Path.Combine(root, repositoryPath));
    }
}
