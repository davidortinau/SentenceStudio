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
    private double _viewportWidth = 390;
    private int _dynamicType = 3;

    internal ThemeAppearance Appearance { get; private set; } =
        ThemeAppearance.Load(new NativePreferences());

    internal NativeSettingsPage? SettingsPage { get; private set; }

    internal AppStyle Style => _style ??= new(Appearance, _viewportWidth, _dynamicType);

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

    internal void ChangeViewportWidth(double width)
    {
        if (width <= 0 || Math.Abs(width - _viewportWidth) < 0.5)
            return;
        _viewportWidth = width;
        _style = null;
        Publish();
    }

    /// <summary>The horizontal size class a split view reported ("compact" or "regular"), or null before the first report.</summary>
    internal string? HorizontalSizeClass { get; private set; }

    /// <summary>Source layouts branch on the horizontal size class (see SplitLayout.IsRegular).</summary>
    internal bool IsRegularWidth =>
        SplitLayout.IsRegular(HorizontalSizeClass, NativeDeviceIdiom.IsPhone, _viewportWidth);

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
