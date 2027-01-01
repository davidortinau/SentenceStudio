namespace SentenceStudio.Native.iOS.Styling;

internal enum TextRole
{
    Brand,
    LoginHeading,
    StatNumber,
    Badge,
    BadgeSmall,
    Display,
    QuizPrompt,
    LargeTitle,
    Title1,
    Title2,
    Title3,
    Body1,
    Body1Strong,
    Body1Bold,
    Body2,
    Body2Strong,
    Small,
    SmallStrong,
    ListTitle,
    Caption1,
    Caption2,
    Button,
    DefaultBody,
    FormLabel,
    Input
}

internal readonly record struct TextMetrics(double Size, int Weight, double LineHeight);

internal static class Typography
{
    // app.css:437-527,790-805,1043-1071. The last <767.98px .ss-display
    // rule is a fixed 1.5rem and does not include --ss-font-scale.
    internal static TextMetrics For(
        TextRole role, double viewportWidth, double fontScale,
        string? themeId = null)
    {
        var mobile = viewportWidth <= 768;
        var scale = fontScale;
        TextMetrics metrics = role switch
        {
            TextRole.Brand => new(20.8 + Math.Min(viewportWidth, 1200) * 0.006,
                700, 1.2),
            TextRole.LoginHeading =>
                new(mobile ? 21.2 + viewportWidth * 0.009 : 32, 500, 1.2),
            TextRole.StatNumber => new(20.8 + Math.Min(viewportWidth, 1200) * 0.006,
                700, 1.5),
            // The SwiftUI line box at 1.0 clips the streak badge's descenders.
            TextRole.Badge => new(16, 700, 1.2),
            TextRole.BadgeSmall => new(12, 700, 1),
            TextRole.Display => viewportWidth < 767.98
                ? new(24, 700, 1.17)
                : new((mobile ? 42 : 60) * scale, 700, 1.17),
            // Display on a wide viewport. On a phone, Display's unscaled 24 pt falls below a scaled
            // Title3 answer; the quiz prompt stays 1.5 times the answer at every font scale.
            TextRole.QuizPrompt => viewportWidth < 767.98
                ? new(30 * scale, 700, 1.17)
                : new((mobile ? 42 : 60) * scale, 700, 1.17),
            TextRole.LargeTitle =>
                new((mobile ? 28 : 34) * scale, 700, 1.21),
            TextRole.Title1 =>
                new((mobile ? 24 : 28) * scale, 500, 1.21),
            TextRole.Title2 => new(22 * scale, 600, 1.27),
            TextRole.Title3 => new(20 * scale, 600, 1.25),
            TextRole.Body1 => new(17 * scale, 400, 1.29),
            TextRole.Body1Strong => new(17 * scale, 600, 1.29),
            TextRole.Body1Bold => new(17 * scale, 700, 1.29),
            TextRole.Body2 => new(15 * scale, 400, 1.33),
            TextRole.Body2Strong => new(15 * scale, 600, 1.33),
            TextRole.Small => new(14, 400, 1.5),
            TextRole.SmallStrong => new(14, 600, 1.5),
            TextRole.ListTitle => new(16, 600, 1.5),
            TextRole.Caption1 => new(13 * scale, 400, 1.38),
            TextRole.Caption2 => new(12 * scale, 400, 1.33),
            TextRole.Button => new(14 * scale, 400, 1.5),
            TextRole.DefaultBody => new(16, 400, 1.5),
            TextRole.FormLabel => new(16, 400, 1.5),
            TextRole.Input => new((mobile ? 16 : 14) * scale, 400, 1.5),
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        return themeId == "sketchy"
            && role is (TextRole.Body1 or TextRole.Body2
                or TextRole.Small or TextRole.Caption1
                or TextRole.Caption2 or TextRole.DefaultBody
                or TextRole.FormLabel
                or TextRole.Input)
            ? metrics with { Weight = 700 }
            : metrics;
    }

    /// <summary>The metrics, or for a role under <paramref name="smallest"/> that size at Body1's line height.</summary>
    internal static TextMetrics AtLeast(double smallest, TextMetrics metrics, double fontScale) =>
        metrics.Size >= smallest * fontScale ? metrics
            : metrics with { Size = smallest * fontScale, LineHeight = 1.29 };

    /// <summary>
    /// Source SourceUiStyle.Input at TextScale: the Input role at scale 1, times the app text size
    /// and the system text size, each one time.
    /// </summary>
    internal static TextMetrics InputAtTextScale(
        double viewportWidth, double fontScale, int dynamicTypeSize, string? themeId = null)
    {
        var metrics = For(TextRole.Input, viewportWidth, 1, themeId);
        return metrics with
        {
            Size = metrics.Size * fontScale * LayoutMetrics.DynamicTypeScale(dynamicTypeSize),
        };
    }
}
