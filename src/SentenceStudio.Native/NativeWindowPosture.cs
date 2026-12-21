namespace SentenceStudio.Native;

/// <summary>Material's window width classes: under 600, 600 to 839, and from 840 dp.</summary>
public enum NativeWindowWidthClass { Compact, Medium, Expanded }

/// <summary>A fold in the window: none, opened flat, or partly folded (Jetpack WindowManager's HALF_OPENED).</summary>
public enum NativeFoldState { None, Flat, HalfOpen }

/// <summary>Which way the hinge runs across the window: vertical (a book) or horizontal (a tabletop).</summary>
public enum NativeHingeOrientation { None, Vertical, Horizontal }

/// <summary>A rectangle in dp (points on iOS), in the window's own coordinates.</summary>
public readonly record struct NativeWindowRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
}

/// <summary>
/// The window as the layout rules see it, with no platform types: its size in dp, the device's
/// smallest width (a phone is under 600), and a foldable's hinge when the window spans it. Each
/// head fills it from its own platform (Android: the configuration and Jetpack WindowManager's
/// folding feature; iOS: the scene's size and the hinge status).
/// </summary>
public readonly record struct NativeWindowPosture(
    double WidthDp,
    double HeightDp,
    double SmallestWidthDp,
    NativeFoldState Fold = NativeFoldState.None,
    NativeHingeOrientation Hinge = NativeHingeOrientation.None,
    NativeWindowRect HingeBounds = default)
{
    /// <summary>Android's phone and tablet line: a device whose smallest width is under this is a phone.</summary>
    public const double TabletSmallestWidth = 600;

    public const double MediumWidth = 600;
    public const double ExpandedWidth = 840;

    public NativeWindowWidthClass WidthClass =>
        WidthDp >= ExpandedWidth ? NativeWindowWidthClass.Expanded
        : WidthDp >= MediumWidth ? NativeWindowWidthClass.Medium
        : NativeWindowWidthClass.Compact;

    public bool IsPhone => SmallestWidthDp < TabletSmallestWidth;

    /// <summary>Partly folded, with a known hinge: the two halves are on the two sides of it.</summary>
    public bool IsHalfOpen => Fold == NativeFoldState.HalfOpen && Hinge != NativeHingeOrientation.None;

    /// <summary>Partly folded with the hinge across the window: the top half stands up.</summary>
    public bool IsTabletop => IsHalfOpen && Hinge == NativeHingeOrientation.Horizontal;

    /// <summary>Partly folded with the hinge down the middle, held like a book.</summary>
    public bool IsBook => IsHalfOpen && Hinge == NativeHingeOrientation.Vertical;
}

/// <summary>Where two panes meet at a hinge: the first pane's length along the split, then the hinge's own width.</summary>
public readonly record struct NativeFoldSplit(NativeHingeOrientation Axis, double FirstDp, double GapDp);
