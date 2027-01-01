using CoreFoundation;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.App;

// Source ApplicationController.Appearance and SetAppearance: the device appearance is read at
// launch, and a change from the Appearance page is saved for the owner and restyles the app.
internal sealed partial class AppController
{
    private AppStyle? _style;
    private (AppStyle Of, AppStyle Page)? _pageStyle;
    private double _viewportWidth = 390;
    private double _viewportHeight;
    private int _dynamicType = 3;

    internal ThemeAppearance Appearance { get; private set; } =
        ThemeAppearance.Load(new NativePreferences());

    internal NativeSettingsPage? SettingsPage { get; private set; }

    internal AppStyle Style => _style ??= new(Appearance, _viewportWidth, _dynamicType, _viewportHeight);

    /// <summary>The style of Study's and the Library's pages (<see cref="AppStyle.Readable"/>).</summary>
    internal AppStyle PageStyle => _pageStyle is { } made && ReferenceEquals(made.Of, Style) ? made.Page
        : (_pageStyle = (Style, Style.Readable())).Value.Page;

    /// <summary>Whether the Library's rows stack; beside another column a page is at least that column's least width.</summary>
    internal bool LibraryRowsStack => NativeAdaptiveLayout.RowsStack(
        IsRegularWidth ? SplitLayout.ContentMinWidth : Style.ViewportWidth, Style.TextScale);

    internal void OpenAppearance() => OpenSettingsPage(NativeSettingsPage.Appearance);

    internal void SelectTheme(string themeId) => SetAppearance(Appearance.Selection.WithTheme(themeId));

    internal void SelectMode(ThemeMode mode) => SetAppearance(Appearance.Selection.WithMode(mode));

    internal void SetFontScale(double scale) =>
        SetAppearance(Appearance.Selection.WithFontScale(SettingsInput.SnapFontScale(scale)));

    /// <summary>
    /// Takes the system text size the root read during its render; the root builds the style
    /// next, and the children restyle on a later publish so the root render does not re-enter.
    /// </summary>
    internal void ChangeDynamicType(string size)
    {
        var index = AppStyle.DynamicTypeIndex(size);
        if (index == _dynamicType)
            return;
        _dynamicType = index;
        _style = null;
        DispatchQueue.MainQueue.DispatchAsync(Publish);
    }

    /// <summary>
    /// A foldable iPhone's hinge as the system last reported it: "closed", "partiallyOpen",
    /// "fullyOpen", or empty before any report and on a device without a hinge.
    /// </summary>
    internal string HingeStatus { get; private set; } = string.Empty;

    /// <summary>A foldable iPhone that is being folded or unfolded: neither flat nor closed.</summary>
    internal bool IsHingePartlyOpen => HingeStatus == "partiallyOpen";

    internal void ChangeHinge(string status)
    {
        if (status == HingeStatus)
            return;
        HingeStatus = status;
        Publish();
    }

    internal void ChangeViewportSize(double width, double height)
    {
        if (width <= 0)
            return;
        // The keyboard takes height from the window and gives it back, while only a turn, a fold
        // or a resized window changes the width: the height is the tallest seen at this width.
        var widthChanged = Math.Abs(width - _viewportWidth) >= 0.5;
        var tallest = widthChanged ? height : Math.Max(_viewportHeight, height);
        if (!widthChanged && Math.Abs(tallest - _viewportHeight) < 0.5)
            return;
        _viewportWidth = width;
        _viewportHeight = tallest;
        _style = null;
        Publish();
    }

    /// <summary>The horizontal size class a split view reported ("compact" or "regular"), or null before the first report.</summary>
    internal string? HorizontalSizeClass { get; private set; }

    /// <summary>Source layouts branch on the horizontal size class (see SplitLayout.IsRegular).</summary>
    internal bool IsRegularWidth =>
        SplitLayout.IsRegular(HorizontalSizeClass, NativeDeviceIdiom.IsPhone, _viewportWidth);

    /// <summary>
    /// A Library page's search field is in the bottom bar, or at the top where a phone has its tab bar at the bottom.
    /// A Duo has it at the side, but when it is open and upright.
    /// </summary>
    internal string LibrarySearchPlacement => SplitLayout.SearchPlacement(NativeDeviceIdiom.IsPhone, _hasControlsAtSide);

    private bool _hasControlsAtSide;

    /// <summary>The hinge is reported only once it moves, so what the controls leave of the window says where they are.</summary>
    internal void ChangeControlsRoom(CoreGraphics.CGRect window, CoreGraphics.CGRect room)
    {
        var atSide = SplitLayout.ControlsAtSide(room.X - window.X, window.GetMaxX() - room.GetMaxX());
        if (atSide == _hasControlsAtSide)
            return;
        _hasControlsAtSide = atSide;
        Publish();
    }

    internal void ChangeHorizontalSizeClass(string sizeClass)
    {
        if (sizeClass == HorizontalSizeClass)
            return;
        HorizontalSizeClass = sizeClass;
        Publish();
    }

    private void SetAppearance(AppearanceSelection selection)
    {
        if (_settings is not { } settings || SettingsPage != NativeSettingsPage.Appearance
            || selection == Appearance.Selection)
            return;
        if (settings.SaveAppearance(selection, ThemeAppearance.Save) is { } saved)
        {
            Appearance = saved;
            _style = null;
        }
        Publish();
    }
}
