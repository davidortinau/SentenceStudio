using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 855: the Compose head applies the profile's display language, as iOS does from its
/// RefreshProfileSummaryAsync. The Compose code needs the Android workload to run, so these
/// read the head's source the way its other contract tests do.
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
        Assert.Contains("LocaleProfileApplication.ApplyLocaleFromProfile(profile)", ownerChecked);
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

    private static string Source(string name)
    {
        var root = typeof(AndroidDisplayLanguageContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
