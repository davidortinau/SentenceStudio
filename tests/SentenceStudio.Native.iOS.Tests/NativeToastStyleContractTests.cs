using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue 846: the iOS toast is the web app's toast (released ToastContainer.razor), a 350 pt card
/// on the elevated surface with a kind bar at the bottom trailing corner, not a full-width alert
/// banner over the top of the page. Every iOS toast goes through AppStyle.MessageToast.
/// </summary>
public sealed class NativeToastStyleContractTests
{
    [Fact]
    public void MessageToast_IsTheWebToastOnEveryApplePlatform()
    {
        var toast = SourceSlice.Between(Source("Styling/AppStyle.cs"),
            "internal Element MessageToast(", "Children = [page],");

        Assert.DoesNotContain("IsMacOS", toast);
        Assert.DoesNotContain("SuccessAlertFill", toast);
        Assert.DoesNotContain("InfoAlertFill", toast);
        Assert.DoesNotContain("Alignment.Top", toast);
        Assert.Contains("var fill = appearance.ElevatedSurface;", toast);
        Assert.Contains("var ink = appearance.Text;", toast);
        Assert.Contains("Placement = Alignment.BottomTrailing,", toast);
        Assert.Contains("MaxBannerWidth = 350,", toast);
        Assert.Contains("AccentLight = accent.Light,", toast);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
