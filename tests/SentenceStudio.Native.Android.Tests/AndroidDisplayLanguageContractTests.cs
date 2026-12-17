using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 855: the Compose head applies the learner's app language, as iOS does from its
/// RefreshProfileSummaryAsync. Since settings by language (docs/settings-by-language.md) it is
/// the choice of the language being studied. The Compose code needs the Android workload to
/// run, so these read the head's source the way its other contract tests do.
/// </summary>
public sealed class AndroidDisplayLanguageContractTests
{
    [Fact]
    public void TheOwnerCheckedProfileReadAppliesTheDisplayLanguage()
    {
        var tabs = Source("AndroidSliceShell.Tabs.cs");
        var refresh = SourceSlice.FromTo(tabs,
            "private async Task RefreshProfileSummaryAsync()", "// ---- Sam's tab slot ----");
        var ownerChecked = SourceSlice.FromTo(refresh,
            "if (request == _profileSummaryRequest && Auth.UserId == owner && HasDashboardOwner(owner))",
            "});");
        // The profile and the studied language's settings, both applied only inside the check.
        Assert.Contains("LocaleProfileApplication.ApplyLocaleFromProfile(profile, settings: languageSettings);",
            ownerChecked);
        Assert.Equal(1, Count(refresh, "ApplyLocaleFromProfile("));

        // Both are read for the owner the check then compares: the one signed in when the read
        // began, never another the session moved to meanwhile.
        var read = SourceSlice.FromTo(refresh, "var request = ++_profileSummaryRequest;", "Publish(() =>");
        Assert.Contains("repository.GetByIdAsync(owner, _lifetime.Token)", read);
        Assert.Contains("repository.GetLanguageSettingsAsync(owner, _lifetime.Token)", read);
        Assert.Contains("UserId: { Length: > 0 } owner }", refresh);
        Assert.Contains("|| !HasDashboardOwner(owner))\n            return;", refresh);
    }

    /// <summary>
    /// A change in Settings by language that moved the app's language is applied at once,
    /// through the same owner-checked read.
    /// </summary>
    [Fact]
    public void AChangeThatMovedTheAppLanguageAppliesItAtOnce()
    {
        var settings = Source("AndroidSliceShell.LanguageSettings.cs");
        Assert.Contains(
            "if (result.AppLanguageMoved)\n                await RefreshProfileSummaryAsync();", settings);
    }

    [Fact]
    public void SignInAndRestoreReadTheProfileAfterTheDashboardLoads()
    {
        var shell = Source("AndroidSliceShell.cs");
        var signIn = SourceSlice.FromTo(shell,
            "await _dashboard.LoadAfterSignInAsync(cancellationToken);",
            "else if (state.Phase == NativePhase.Ready");
        Assert.Contains("await RefreshProfileSummaryAsync();", signIn);
    }

    private static int Count(string source, string text) =>
        source.Split(text, StringSplitOptions.None).Length - 1;

    private static string Source(string name)
    {
        var root = typeof(AndroidDisplayLanguageContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
