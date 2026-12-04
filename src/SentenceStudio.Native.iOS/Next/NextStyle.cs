using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

internal enum NextTextTone { Body, Secondary, Tertiary, Primary, OnPrimary, Success, Danger, Warning }

/// <summary>
/// The released SourceUiStyle roles on Next: the theme root and the type roles, from the same
/// SourceUiAppearance and SourceUiTypography tables (docs/swiftui-next/visual-system.md).
/// </summary>
internal sealed class NextStyle(SourceUiAppearance appearance, double viewportWidth, int dynamicType)
{
    // SwiftUI DynamicTypeSize names in order; the index matches SourceUiLayout.DynamicTypeScale.
    private static readonly string[] DynamicTypeNames =
    [
        "xSmall", "small", "medium", "large", "xLarge", "xxLarge", "xxxLarge",
        "accessibility1", "accessibility2", "accessibility3", "accessibility4", "accessibility5",
    ];

    internal SourceUiAppearance Appearance => appearance;
    internal AppearanceSelection Selection => appearance.Selection;

    internal static int DynamicTypeIndex(string name)
    {
        var index = Array.IndexOf(DynamicTypeNames, name);
        return index < 0 ? 3 : index;
    }

    // Source SourceUiStyle.TextScale: the system text size times the app's text size.
    internal double TextScale =>
        SourceUiLayout.DynamicTypeScale(dynamicType) * appearance.Selection.FontScale;

    /// <summary>Source SourceUiStyle.Page and ApplicationScene: tint, text and page colours, and the mode.</summary>
    internal Theme Root(string key, Element child, Action<string> dynamicTypeChanged,
        Action<double> widthChanged) => new(key)
    {
        TintLight = appearance.Primary.Light,
        TintDark = appearance.Primary.Dark,
        ForegroundLight = appearance.Text.Light,
        ForegroundDark = appearance.Text.Dark,
        BackgroundLight = appearance.BodyBackground.Light,
        BackgroundDark = appearance.BodyBackground.Dark,
        ColorScheme = appearance.Selection.Mode switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Dark => "dark",
            _ => "system",
        },
        DynamicTypeChanged = dynamicTypeChanged,
        WidthChanged = widthChanged,
        Children = [child],
    };

    /// <summary>Source SourceUiStyle.Text: the role's size, weight, line height, theme face and tone.</summary>
    internal StyledText Text(string key, string value, SourceTextRole role,
        NextTextTone tone = NextTextTone.Body, bool heading = false, bool strong = false)
    {
        var metrics = SourceUiTypography.For(role, viewportWidth,
            appearance.Selection.FontScale, appearance.Selection.ThemeId);
        // Source WithTypography draws the role at the system text size as well.
        var size = metrics.Size * SourceUiLayout.DynamicTypeScale(dynamicType);
        var color = Tone(tone);
        return new StyledText(key)
        {
            Value = value,
            Size = size,
            Weight = appearance.FontWeight(metrics.Weight, heading, strong),
            LineHeight = metrics.LineHeight,
            FontName = appearance.FontPostScriptName(metrics.Weight, heading, strong) ?? string.Empty,
            ColorLight = color.Light,
            ColorDark = color.Dark,
        };
    }

    /// <summary>A filled circle drawn as text in the role's colours (no Circle shape on Next yet, request R5).</summary>
    internal StyledText Dot(string key, SourceColorPair color, double size) => new(key)
    {
        Value = "\u25CF",
        Size = size,
        ColorLight = color.Light,
        ColorDark = color.Dark,
    };

    private SourceColorPair Tone(NextTextTone tone) => tone switch
    {
        NextTextTone.Secondary => appearance.SecondaryText,
        NextTextTone.Tertiary => appearance.TertiaryText,
        NextTextTone.Primary => appearance.Primary,
        NextTextTone.OnPrimary => appearance.OnPrimary,
        NextTextTone.Success => appearance.Success,
        NextTextTone.Danger => appearance.Danger,
        NextTextTone.Warning => appearance.Warning,
        _ => appearance.Text,
    };
}
