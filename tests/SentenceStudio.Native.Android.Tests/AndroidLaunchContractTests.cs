using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The app icon and launch screen are the design's (scripts/draw-icons.py), and the launch look
/// stays until sign-in is resolved, as on iOS (25fef602).
/// </summary>
public sealed class AndroidLaunchContractTests
{
    [Fact]
    public void IconAndSplashAreTheDesignsTenDots()
    {
        var colors = Text("Resources/values/colors.xml");
        Assert.Contains("<color name=\"launch_background\">#1f0b04</color>", colors);
        Assert.Contains("<color name=\"app_icon_background\">#2a0f05</color>", colors);
        // The Compose launch look draws the same color and dots as the system splash (no flash at handoff).
        Assert.Contains("Color.FromHex(\"#1f0b04\")", Text("AndroidSliceShell.Launch.cs"));
        Assert.Contains("Resource.Drawable.appicon_foreground", Text("AndroidSliceShell.Launch.cs"));
        foreach (var styles in new[] { "Resources/values/styles.xml", "Resources/values-night/styles.xml" })
        {
            var style = Text(styles);
            Assert.Contains("android:windowSplashScreenBackground\">@color/launch_background", style);
            Assert.Contains("android:windowSplashScreenAnimatedIcon\">@drawable/launch_icon", style);
        }
        var launchIcon = Text("Resources/drawable/launch_icon.xml");
        Assert.Contains("android:width=\"108dp\" android:height=\"108dp\" android:gravity=\"center\"", launchIcon);
        Assert.Contains("@drawable/appicon_foreground", launchIcon);
        var adaptive = Text("Resources/mipmap-anydpi-v26/appicon.xml");
        Assert.Contains("<background android:drawable=\"@color/app_icon_background\" />", adaptive);
        Assert.Contains("<foreground android:drawable=\"@drawable/appicon_foreground\" />", adaptive);
        Assert.Contains("<monochrome android:drawable=\"@drawable/appicon_monochrome\" />", adaptive);
        foreach (var layer in new[] { "appicon_foreground", "appicon_monochrome" })
        {
            var dots = Regex.Matches(Text($"Resources/drawable/{layer}.xml"), @"pathData=""M([\d.]+) ([\d.]+)a([\d.]+) ");
            Assert.Equal(10, dots.Count);
            // A launcher's mask may leave no more than a circle of 66 of the 108.
            Assert.All(dots, dot =>
            {
                double Part(int at) => double.Parse(dot.Groups[at].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.InRange(Math.Sqrt(Math.Pow(Part(1) + Part(3) - 54, 2) + Math.Pow(Part(2) - 54, 2)) + Part(3), 0, 33);
            });
        }
        foreach (var manifest in new[] { "Properties/AndroidManifest.Debug.xml", "Properties/AndroidManifest.Release.xml" })
        {
            var text = Text(manifest);
            Assert.Contains("android:icon=\"@mipmap/appicon\"", text);
            Assert.Contains("android:roundIcon=\"@mipmap/appicon\"", text);
        }
    }

    [Fact]
    public void LaunchLookStaysUntilSignInIsResolvedAndAlwaysEnds()
    {
        var shell = Text("AndroidSliceShell.cs");
        var compose = Text("AndroidSliceShell.Compose.cs");
        Assert.Contains("if (_launching)\n        {\n            theme.Add(RenderLaunch());", compose);
        // Before any shell content, so Sign In is never drawn first.
        Assert.True(compose.IndexOf("if (_launching)", StringComparison.Ordinal)
            < compose.IndexOf("var content = new Column", StringComparison.Ordinal));
        var initialize = SourceSlice.From(shell, "private async Task InitializeNormalAsync(");
        initialize = SourceSlice.Until(initialize, "\n    }\n");
        Assert.Matches(new Regex(@"finally\s*\{[^}]*Publish\(EndLaunch\);", RegexOptions.Singleline), initialize);
        // It ends with Study, or with a screen of the start that asks for somebody.
        var study = SourceSlice.From(shell, "private async Task ShowStudyAsync(");
        study = SourceSlice.Until(study, "\n    }\n");
        Assert.True(study.IndexOf("Destination = NativeDestination.Dashboard;", StringComparison.Ordinal)
            < study.IndexOf("EndLaunch();", StringComparison.Ordinal));
        Assert.DoesNotContain("EndLaunch();", SourceSlice.Until(SourceSlice.From(shell, "private async Task HandleAuthAsync("), "\n    }\n"));
        Assert.Contains("if (AndroidStartRules.NeedsSomebody(state))\n                EndLaunch();", Text("AndroidSliceShell.Start.cs"));
        var launch = Text("AndroidSliceShell.Launch.cs");
        Assert.Contains("TestTag(\"native.launch\")", launch);
        Assert.Contains("semantics.ContentDescription(", launch);
        Assert.Contains("native.launch.progress", launch);
    }

    private static string Text(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");

    private static string Root => typeof(AndroidLaunchContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
