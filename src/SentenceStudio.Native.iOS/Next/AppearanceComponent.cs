using System.Globalization;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Source Features/Settings/AppearanceSettingsView: one untitled Section with the theme label
/// and swatches, the System/Light/Dark segmented picker, and the text size slider. Each change
/// is saved for the owner at once and restyles the app.
/// </summary>
internal sealed class AppearanceComponent(
    Func<NextStyle> readStyle,
    Func<SettingsState> readState,
    Func<string, string> text,
    Action<string> selectTheme,
    Action<ThemeMode> selectMode,
    Action<double> setFontScale) : Component
{
    protected override Element Body() => NextFormPage.Screen(new Form(NextFormPage.FormId)
    {
        TitleDisplayMode = "inline",
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = text("Settings_AppearanceSection"),
        Children = PageSections(),
    });

    /// <summary>The page's sections, so a host can show them inside another settings form.</summary>
    internal Element[] PageSections()
    {
        var style = readStyle();
        var state = readState();
        if (state is not { IsOpen: true, OwnerBlocked: false })
            return [new Section("native.settings.appearance.unavailable.section")
            {
                Children = [style.Text("native.settings.appearance.unavailable",
                    text("NativeSettings_OwnerUnavailable"), SourceTextRole.Body1)]
            }];
        var selection = style.Selection;
        var percent = string.Format(CultureInfo.CurrentCulture, text("Settings_TextSizeLabel"),
            (int)Math.Round(selection.FontScale * 100));
        var sections = new List<Element>
        {
            new Section("native.settings.appearance.section")
            {
                Children =
                [
                    new Surface("native.settings.theme.group")
                    {
                        Alignment = "leading",
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Spacing = SourceUiLayout.ItemGap,
                        Children = [style.Text("native.settings.theme.label",
                            text("Settings_ThemeLabel"), SourceTextRole.Body1),
                            Swatches(style, text, selectTheme)],
                    },
                    new Picker("native.settings.mode")
                    {
                        SystemFont = true,
                        Title = text("Settings_ModeLabel"),
                        // Source AppearanceSettingsView.cs:53: the segments are named by the title.
                        AccessibilityText = text("Settings_ModeLabel"),
                        Style = "segmented",
                        Options =
                        [
                            new PickerOption { Value = "system", Title = text("Settings_SystemMode") },
                            new PickerOption { Value = "light", Title = text("Settings_LightMode") },
                            new PickerOption { Value = "dark", Title = text("Settings_DarkMode") },
                        ],
                        Selection = selection.Mode.ToToken(),
                        Changed = value =>
                        {
                            if (ThemeModeExtensions.TryParse(value, out var mode))
                                selectMode(mode);
                        },
                    },
                    // Source: a flexible-width VStack with the item gap between the rows.
                    new Surface("native.settings.scale.group")
                    {
                        Spacing = SourceUiLayout.ItemGap,
                        FlexibleWidth = true,
                        Children =
                        [
                            style.Text("native.settings.scale.label", percent, SourceTextRole.Body1),
                            new Slider("native.settings.text-size")
                            {
                                // Source AppearanceSettingsView.cs:69-79: the title and the one
                                // spoken name are the size.
                                // A macOS Slider shows its title as a row label; the text row above already shows it.
                                Title = OperatingSystem.IsMacOS() ? string.Empty : percent, AccessibilityText = percent,
                                Minimum = AppearanceSelection.MinFontScale,
                                Maximum = AppearanceSelection.MaxFontScale,
                                // No Step: the source slider is continuous (no tick marks) and
                                // the controller snaps the value.
                                Value = selection.FontScale,
                                Changed = setFontScale,
                            },
                            new HStack("native.settings.scale.ends")
                            {
                                Children =
                                [
                                    style.Text("native.settings.scale.min", "85%",
                                        SourceTextRole.Caption1, NextTextTone.Secondary),
                                    // Source AppearanceSettingsView.cs:96-97: 150% fills the rest
                                    // of the row at its trailing edge (WithFlexibleWidth), no Spacer.
                                    new Surface("native.settings.scale.max.frame")
                                    {
                                        FlexibleWidth = true,
                                        FrameAlignment = "trailing",
                                        Children = [style.Text("native.settings.scale.max", "150%",
                                            SourceTextRole.Caption1, NextTextTone.Secondary)],
                                    },
                                ],
                            },
                        ],
                    },
                ],
            },
        };
        return sections.ToArray();
    }

    // Source: a 2-column LazyVGrid of bordered swatch cards at the theme radius.
    private static Element Swatches(NextStyle style, Func<string, string> text,
        Action<string> selectTheme) => new VGrid("native.settings.theme.grid")
    {
        Columns = 2,
        Spacing = SourceUiLayout.ItemGap,
        RowSpacing = SourceUiLayout.ItemGap,
        Children = ThemeCatalog.All.Select(theme => Swatch(style, text, selectTheme, theme)).ToArray(),
    };

    private static Element Swatch(NextStyle style, Func<string, string> text,
        Action<string> selectTheme, ThemeDescriptor theme)
    {
        var chosen = style.Selection.ThemeId == theme.Id;
        var label = text(theme.LocalizationKey);
        return new ActionButton($"native.settings.theme.{theme.Id}")
        {
            Style = "plain",
            // Source AppearanceSettingsView.cs:43-46: the chosen swatch says "<name> selected".
            AccessibilityText = chosen
                ? string.Format(CultureInfo.CurrentCulture, text("Selected"), label) : label,
            // The released tile also has the Selected trait (g11/cap-rel appearance-0-tree.txt).
            AccessibilitySelected = chosen,
            Action = () => selectTheme(theme.Id),
            Children =
            [
                new Surface($"native.settings.theme.{theme.Id}.content")
                {
                    // Source: the colours and the name each centred in the swatch.
                    Alignment = "center",
                    Spacing = SourceUiLayout.ItemGap,
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    MinHeight = SourceUiLayout.MinimumTouchHeight,
                    PaddingTop = 8,
                    PaddingLeading = 8,
                    PaddingBottom = 8,
                    PaddingTrailing = 8,
                    CornerRadius = style.Appearance.BootstrapRadius,
                    FillLight = AppColors.Page.Light,
                    FillDark = AppColors.Page.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = 1,
                    Children =
                    [
                        new HStack($"native.settings.theme.{theme.Id}.colors")
                        {
                            Children =
                            [
                                new AppCircle($"native.settings.theme.{theme.Id}.primary")
                                {
                                    Diameter = 24,
                                    FillLight = theme.Light.Primary.Hex,
                                    FillDark = theme.Dark.Primary.Hex,
                                },
                                new AppCircle($"native.settings.theme.{theme.Id}.accent")
                                {
                                    Diameter = 24,
                                    FillLight = theme.Light.Accent.Hex,
                                    FillDark = theme.Dark.Accent.Hex,
                                },
                                // Source AppearanceSettingsView.cs:31: an untinted Views.Image at the inherited
                                // font and the bridge's large image scale, so the text colour.
                                NextStyle.Glyph($"native.settings.theme.{theme.Id}.chosen",
                                    chosen ? "checkmark.circle.fill" : "circle", AppColors.Text,
                                    imageScale: NextStyle.SourceImageScale),
                            ],
                        },
                        style.Text($"native.settings.theme.{theme.Id}.name",
                            label, SourceTextRole.Caption1),
                    ],
                },
            ],
        };
    }
}
