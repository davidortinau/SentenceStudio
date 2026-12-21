namespace SentenceStudio.Native.Android;

/// <summary>
/// Turns what Android reports about the window (its configuration in dp, Jetpack WindowManager's
/// folding feature in pixels) into the head-neutral <see cref="NativeWindowPosture"/>. Plain
/// values only, so the mapping is tested without a device.
/// </summary>
internal static class AndroidWindowPosture
{
    /// <summary>A folding feature as WindowManager reports it: its state, its orientation and its bounds in window pixels.</summary>
    internal readonly record struct Fold(bool HalfOpened, bool Vertical, int Left, int Top, int Right, int Bottom);

    internal static NativeWindowPosture From(int widthDp, int heightDp, int smallestWidthDp, Fold? fold, float density)
    {
        var window = new NativeWindowPosture(widthDp, heightDp, smallestWidthDp);
        if (fold is not { } feature)
            return window;
        var scale = density > 0 && float.IsFinite(density) ? density : 1f;
        return window with
        {
            Fold = feature.HalfOpened ? NativeFoldState.HalfOpen : NativeFoldState.Flat,
            Hinge = feature.Vertical ? NativeHingeOrientation.Vertical : NativeHingeOrientation.Horizontal,
            HingeBounds = new NativeWindowRect(feature.Left / scale, feature.Top / scale,
                feature.Right / scale, feature.Bottom / scale),
        };
    }

    /// <summary>A length in window pixels as dp.</summary>
    internal static double Dp(int pixels, float density) =>
        density > 0 && float.IsFinite(density) ? pixels / density : pixels;
}
