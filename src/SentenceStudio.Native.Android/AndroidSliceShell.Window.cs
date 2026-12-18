using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Window.Layout;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The window and a foldable's hinge for the layout rules (<see cref="NativeAdaptiveLayout"/>).
/// The fold comes from Jetpack WindowManager (androidx.window, already referenced by the Compose
/// package), collected in the root composition so a fold or unfold redraws the screen; the size
/// is the activity's configuration, read when asked.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private AndroidWindowPosture.Fold? _fold;

    /// <summary>Called once per root composition (Build): the latest folding feature, or none.</summary>
    private void CollectWindowFold(IComposer composer)
    {
        var info = composer.CollectWindowLayoutInfo(activity).Value;
        _fold = null;
        if (info is null)
            return;
        foreach (var feature in info.DisplayFeatures)
        {
            if (feature is not IFoldingFeature folding || folding.Bounds is not { } bounds)
                continue;
            _fold = new AndroidWindowPosture.Fold(
                HalfOpened: Equals(folding.State, FoldingFeatureState.HalfOpened),
                Vertical: Equals(folding.Orientation, FoldingFeatureOrientation.Vertical),
                bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            break;
        }
    }

    private int SmallestWidthDp => activity.Resources?.Configuration?.SmallestScreenWidthDp ?? 0;

    private float WindowDensity => activity.Resources?.DisplayMetrics?.Density is > 0f and var density
        ? density : 1f;

    private NativeWindowPosture WindowPosture =>
        AndroidWindowPosture.From(WindowWidthDp, WindowHeightDp, SmallestWidthDp, _fold, WindowDensity);

    /// <summary>
    /// The shell's content in the window, in dp: inside the system bars, which the root column
    /// pads by (SystemBarsPadding). A hinge's bounds are in window coordinates, so a page that
    /// splits at it measures from here.
    /// </summary>
    private NativeWindowRect ContentBoxDp
    {
        get
        {
            var decor = activity.Window?.DecorView;
            var insets = decor?.RootWindowInsets?.GetInsets(global::Android.Views.WindowInsets.Type.SystemBars());
            if (decor is null || decor.Width <= 0 || decor.Height <= 0)
                return new NativeWindowRect(0, 0, WindowWidthDp, WindowHeightDp);
            var density = WindowDensity;
            return new NativeWindowRect(
                AndroidWindowPosture.Dp(insets?.Left ?? 0, density),
                AndroidWindowPosture.Dp(insets?.Top ?? 0, density),
                AndroidWindowPosture.Dp(decor.Width - (insets?.Right ?? 0), density),
                AndroidWindowPosture.Dp(decor.Height - (insets?.Bottom ?? 0), density));
        }
    }

    /// <summary>
    /// Where a page that fills the content box from <paramref name="topDp"/> below its top meets
    /// a partly folded hinge; null when the window is not partly folded or a side would be too small.
    /// </summary>
    private NativeFoldSplit? ContentFoldSplit(double topDp = 0)
    {
        var window = WindowPosture;
        if (!window.IsHalfOpen)
            return null;
        var box = ContentBoxDp;
        return window.Hinge == NativeHingeOrientation.Vertical
            ? NativeAdaptiveLayout.HalfSplit(window, box.Left, box.Width)
            : NativeAdaptiveLayout.HalfSplit(window, box.Top + topDp, box.Height - topDp);
    }
}
