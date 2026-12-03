using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidShadowingSeekTests
{
    private static string Screen() => File.ReadAllText(Path.Combine(
        Path.GetFullPath(typeof(AndroidShadowingSeekTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!),
        "AndroidSliceShell.Shadowing.Compose.cs"));

    [Fact]
    public void TouchOnTheWaveformSeeksThePlayHeadThroughTheSharedPresenter()
    {
        var screen = Screen();
        Assert.Contains(".DetectTapGestures(", screen);
        Assert.Contains("presenter.SeekAsync(", screen);
        Assert.Contains("NativeShadowingAccess.Seek", screen);
        // Offsets are pixels and the layout width is dp: the fraction needs the density.
        Assert.Contains("DisplayMetrics?.Density", screen);
    }
}
