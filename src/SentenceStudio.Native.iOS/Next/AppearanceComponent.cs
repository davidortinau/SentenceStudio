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
    protected override Element Body()
    {
        var style = readStyle();
        var state = readState();
        if (state is not { IsOpen: true, OwnerBlocked: false })
            return new Form("native.settings.appearance.form")
            {
                Title = text("Settings_AppearanceSection"),
                Children = [new Section("native.settings.appearance.unavailable.section")
                {
                    Children = [style.Text("native.settings.appearance.unavailable",
                        text("NativeSettings_OwnerUnavailable"), SourceTextRole.Body1)]
                }],
            };
        var selection = style.Selection;
        var percent = string.Format(CultureInfo.CurrentCulture, text("Settings_TextSizeLabel"),
            (int)Math.Round(selection.FontScale * 100));
        var sections = new List<Element>
        {
            new Section("native.settings.appearance.section")
            {
                Children =
                [
                    new VStack("native.settings.theme.group")
                    {
                        Children = [style.Text("native.settings.theme.label",
                            text("Settings_ThemeLabel"), SourceTextRole.Body1), .. Swatches(style)],
                    },
                    new Picker("native.settings.mode")
                    {
                        Title = text("Settings_ModeLabel"),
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
                    new VStack("native.settings.scale.group")
                    {
                        Children =
                        [
                            style.Text("native.settings.scale.label", percent, SourceTextRole.Body1),
                            new Slider("native.settings.text-size")
                            {
                                Title = percent,
                                Minimum = AppearanceSelection.MinFontScale,
                                Maximum = AppearanceSelection.MaxFontScale,
                                Step = 0.05,
                                Value = selection.FontScale,
                                Changed = setFontScale,
                            },
                            new HStack("native.settings.scale.ends")
                            {
                                Children =
                                [
                                    style.Text("native.settings.scale.min", "85%",
                                        SourceTextRole.Caption1, NextTextTone.Secondary),
                                    new Spacer("native.settings.scale.gap"),
                                    style.Text("native.settings.scale.max", "150%",
                                        SourceTextRole.Caption1, NextTextTone.Secondary),
                                ],
                            },
                        ],
                    },
                ],
            },
        };
        if (state.FeedbackKey is { } feedback)
            sections.Add(new Section("native.settings.appearance.section.feedback")
            {
                Children = [style.Text("native.settings.appearance.feedback", text(feedback),
                    SourceTextRole.Body1, NextTextTone.Danger)]
            });
        return new Form("native.settings.appearance.form")
        {
            Title = text("Settings_AppearanceSection"),
            Children = sections.ToArray(),
        };
    }

    // Source: a 2-column LazyVGrid of swatch buttons. Next has no grid (request R6), so each
    // pair of themes is an HStack row in catalog order.
    private IEnumerable<Element> Swatches(NextStyle style) =>
        ThemeCatalog.All.Chunk(2).Select((pair, row) => (Element)new HStack(
            $"native.settings.theme.row.{row}")
        {
            Children = pair.Select(theme => Swatch(style, theme)).ToArray(),
        });

    private Element Swatch(NextStyle style, ThemeDescriptor theme)
    {
        var chosen = style.Selection.ThemeId == theme.Id;
        return new Button($"native.settings.theme.{theme.Id}")
        {
            Style = "plain",
            Action = () => selectTheme(theme.Id),
            Children =
            [
                new VStack($"native.settings.theme.{theme.Id}.content")
                {
                    Children =
                    [
                        new HStack($"native.settings.theme.{theme.Id}.colors")
                        {
                            Children =
                            [
                                style.Dot($"native.settings.theme.{theme.Id}.primary",
                                    new(theme.Light.Primary.Hex, theme.Dark.Primary.Hex), 24),
                                style.Dot($"native.settings.theme.{theme.Id}.accent",
                                    new(theme.Light.Accent.Hex, theme.Dark.Accent.Hex), 24),
                                new Symbol($"native.settings.theme.{theme.Id}.chosen")
                                {
                                    Name = chosen ? "checkmark.circle.fill" : "circle",
                                },
                            ],
                        },
                        style.Text($"native.settings.theme.{theme.Id}.name",
                            text(theme.LocalizationKey), SourceTextRole.Caption1),
                    ],
                },
            ],
        };
    }
}
