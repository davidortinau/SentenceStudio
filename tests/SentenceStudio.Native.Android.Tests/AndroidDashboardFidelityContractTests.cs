using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>W3 Dashboard source fidelity on Android that the Study redesign kept.</summary>
public sealed class AndroidDashboardFidelityContractTests
{
    [Fact]
    public void QuickStartCreatesTheSourceStarterSkillOnlyAfterANewStarter()
    {
        var wiring = Source("AndroidSliceShell.Resources.cs");
        Assert.Contains("if (created.Result == NativeResourceMutationResult.Success)\n"
            + "                        await _dashboard.EnsureStarterSkillAsync(cancellationToken);",
            wiring);
    }

    [Fact]
    public void NewDashboardIconsSupplyTheModifierTheImageVectorBridgeRequires()
    {
        var sources = Source("AndroidSliceShell.Dashboard.Compose.cs")
            + Source("AndroidSliceShell.StudyBoard.Compose.cs");
        // Every icon the Study page makes, "new Icon(" or a target-typed "new(", gives a size.
        const string start = @"new(?: Icon)?\((?:Resource\.Drawable\.|Icons\.)";
        var icons = Regex.Matches(sources, start).Count;
        Assert.True(icons >= 15);
        Assert.Equal(icons, Regex.Matches(sources,
            start + @"[^{}]*?\)\s*\{\s*Modifier\s*=\s*Modifier\.Size\(",
            RegexOptions.Singleline).Count);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidDashboardFidelityContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
