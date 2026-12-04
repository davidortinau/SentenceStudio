using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// Source ApplicationController.Appearance and SetAppearance: the device appearance is read at
// launch, and a change from the Appearance page is saved for the owner and restyles the app.
internal sealed partial class NextApplicationController
{
    private NextStyle? _style;
    private double _viewportWidth = 390;
    private int _dynamicType = 3;

    internal SourceUiAppearance Appearance { get; private set; } =
        SourceUiAppearance.Load(new NativePreferences());

    internal NativeSettingsPage? SettingsPage { get; private set; }

    internal NextStyle Style => _style ??= new(Appearance, _viewportWidth, _dynamicType);

    internal void OpenAppearance() => OpenSettingsPage(NativeSettingsPage.Appearance);

    internal void SelectTheme(string themeId) => SetAppearance(Appearance.Selection.WithTheme(themeId));

    internal void SelectMode(ThemeMode mode) => SetAppearance(Appearance.Selection.WithMode(mode));

    internal void SetFontScale(double scale) =>
        SetAppearance(Appearance.Selection.WithFontScale(SettingsInput.SnapFontScale(scale)));

    internal void ChangeDynamicType(string size)
    {
        var index = NextStyle.DynamicTypeIndex(size);
        if (index == _dynamicType)
            return;
        _dynamicType = index;
        _style = null;
        Publish();
    }

    internal void ChangeViewportWidth(double width)
    {
        if (width <= 0 || Math.Abs(width - _viewportWidth) < 0.5)
            return;
        _viewportWidth = width;
        _style = null;
        Publish();
    }

    private void SetAppearance(AppearanceSelection selection)
    {
        if (_settings is not { } settings || SettingsPage != NativeSettingsPage.Appearance
            || selection == Appearance.Selection)
            return;
        if (settings.SaveAppearance(selection, SourceUiAppearance.Save) is { } saved)
        {
            Appearance = saved;
            _style = null;
        }
        Publish();
    }
}
