using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// Parts the slice 8B activity pages share: the scrolling page, the summary stat, the stats card,
// the previous / position / next row and the busy Grade button.
internal static class NextActivityParts
{
    private static string Text(string key) => NextApplicationController.Text(key);

    /// <summary>
    /// Source activity page: Scroll(VStack padded 16 and the gutter, PageGap apart). maxWidth caps
    /// the padded column (padding is inside the cap).
    /// </summary>
    internal static Scroll Page(string key, string contentKey, string title, IEnumerable<Element> items,
        NextStyle style, bool centered = false, double maxWidth = 0)
    {
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        return new Scroll(key)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            // A tap on the page closes the keyboard; a drag closes it as the page scrolls.
            DismissKeyboardOnTap = true,
            ScrollDismissesKeyboard = "interactively",
            Title = title,
            Padding = 0,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            Children =
            [
                new Surface(contentKey)
                {
                    Spacing = SourceUiLayout.PageGap,
                    FlexibleWidth = true,
                    // A capped column is centred on the page, as the source WithFlexibleWidth(max, Center).
                    MaxWidth = maxWidth,
                    FrameAlignment = centered || maxWidth > 0 ? "center" : "leading",
                    Alignment = centered ? "center" : "leading",
                    PaddingTop = 16,
                    PaddingLeading = gutter,
                    PaddingTrailing = gutter,
                    PaddingBottom = 16,
                    Children = [.. items],
                },
            ],
        };
    }

    /// <summary>Source Stat: the value in Title2 in its colour over the Small secondary label.</summary>
    internal static Surface Stat(string id, string value, string label, SourceColorPair color, NextStyle style,
        double spacing = 2) => new(id)
    {
        Spacing = spacing,
        Alignment = "center",
        AccessibilityText = $"{label} {value}",
        Children =
        [
            style.Text(id + ".value", value, SourceTextRole.Title2, color: color),
            style.Text(id + ".label", label, SourceTextRole.Small, NextTextTone.Secondary),
        ],
    };

    /// <summary>
    /// Source style.Card(stats, maxWidth): the card is as wide as the page up to maxWidth,
    /// centred, with the stats row centred in it.
    /// </summary>
    internal static Surface StatsCard(string key, Element[] stats, double statSpacing, double padding,
        double maxWidth) =>
        NextStyle.CenteredRow(key + ".frame", new Surface(key)
        {
            Alignment = "center",
            FlexibleWidth = true,
            MaxWidth = maxWidth,
            FrameAlignment = "center",
            PaddingTop = padding,
            PaddingBottom = padding,
            PaddingLeading = padding,
            PaddingTrailing = padding,
            CornerRadius = 16,
            FillLight = NextRoles.Card,
            FillDark = NextRoles.Card,
            Children =
            [
                new Surface(key + ".row") { Axis = "horizontal", Spacing = statSpacing, Children = stats },
            ],
        });

    /// <summary>Source summary heading: the symbol and the Title1 heading, centred.</summary>
    internal static Surface Heading(string key, string symbol, string title, NextStyle style,
        string symbolRole = NextRoles.Text) =>
        NextStyle.CenteredRow(key + ".frame", new Surface(key)
        {
            Axis = "horizontal",
            Spacing = 8,
            Alignment = "center",
            Children =
            [
                NextStyle.Glyph(key + ".icon", symbol, symbolRole, imageScale: NextStyle.SourceImageScale),
                style.Text(key + ".text", title, SourceTextRole.Title1, heading: true),
            ],
        });

    /// <summary>
    /// Source navigation row: chevron.left, "i / total" in Body2 secondary centred, chevron.right.
    /// </summary>
    internal static Surface Navigator(string key, string previousId, string positionId, string nextId,
        int index, int total, bool canPrevious, bool canNext, Action previous, Action next, NextStyle style,
        bool bordered)
    {
        ActionButton Chevron(string id, string symbol, string label, bool enabled, Action action) => new(id)
        {
            Title = string.Empty,
            Symbol = symbol,
            ImageScale = NextStyle.SourceImageScale,
            Style = bordered ? "bordered" : "plain",
            IsEnabled = enabled,
            MinHeight = SourceUiLayout.MinimumTouchHeight,
            AccessibilityText = label,
            Action = action,
        };
        return new Surface(key)
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                Chevron(previousId, "chevron.left", Text("Common_Previous"), canPrevious, previous),
                new Surface(positionId + ".frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children =
                    [
                        style.Text(positionId, string.Format(CultureInfo.CurrentCulture, "{0} / {1}",
                            index + 1, total), SourceTextRole.Body2, NextTextTone.Secondary),
                    ],
                },
                Chevron(nextId, "chevron.right", Text("Common_Next"), canNext, next),
            ],
        };
    }

    /// <summary>Source: while grading, Grade is the disabled custom button with only a spinner in it.</summary>
    internal static Surface BusyButton(string id, string label, NextStyle style) => new(id)
    {
        MinHeight = SourceUiLayout.MinimumTouchHeight,
        Alignment = "center",
        FrameAlignment = "center",
        PaddingLeading = 14,
        PaddingTrailing = 14,
        CornerRadius = style.Appearance.BootstrapRadius,
        BorderLight = style.Appearance.Text.Light,
        BorderDark = style.Appearance.Text.Dark,
        BorderWidth = style.Appearance.BootstrapBaseButtonBorderWidth,
        Opacity = 0.65,
        AccessibilityText = label,
        Children = [new Progress(id + ".progress")],
    };

    /// <summary>Source score: the percent in Body2Strong (80+ success, 50+ warning, else danger) over the label.</summary>
    internal static Surface Score(string id, double value, string label, NextStyle style)
    {
        var appearance = style.Appearance;
        var color = NativeTranslationFeedback.Tone(value) switch
        {
            NativeScoreTone.Success => appearance.Success,
            NativeScoreTone.Warning => appearance.Warning,
            _ => appearance.Danger,
        };
        var percent = $"{(int)value}%";
        return new Surface(id)
        {
            Spacing = 2,
            Alignment = "center",
            AccessibilityText = $"{label} {percent}",
            Children =
            [
                style.Text(id + ".value", percent, SourceTextRole.Body2Strong, color: color),
                style.Text(id + ".label", label, SourceTextRole.Small, NextTextTone.Secondary),
            ],
        };
    }

    /// <summary>Source empty state: the message, then Go Back.</summary>
    internal static IEnumerable<Element> EmptyOrError(bool empty, string id, string message, string backId,
        Action back, NextStyle style)
    {
        yield return empty
            ? style.Text(id, message, SourceTextRole.Body1, NextTextTone.Secondary)
            : style.InlineMessage(id, message, NativeMessageKind.Error, Text);
        yield return style.Button(backId, Text("Common_GoBack"), back, NextButtonRole.Secondary);
    }

    /// <summary>
    /// Source answer field: the tertiary placeholder, Korean speech, the focus binding and
    /// Return-key submit that also closes the keyboard (source OnSubmit).
    /// </summary>
    internal static TextField Field(string id, string placeholder, string value, Action<string> changed,
        Action submit, bool enabled, bool focused, Action<bool> focusChanged, string speechLanguage = "ko-KR") =>
        new(id)
        {
            LineHeight = NextStyle.InputLineHeight,
            Placeholder = placeholder,
            AccessibilityText = placeholder,
            Value = value,
            IsEnabled = enabled,
            PlaceholderColorLight = NextRoles.Tertiary,
            PlaceholderColorDark = NextRoles.Tertiary,
            SpeechLanguage = speechLanguage,
            Focused = focused,
            FocusChanged = focusChanged,
            SubmitBehavior = "dismiss",
            Submitted = _ => submit(),
            Changed = changed,
        };

    /// <summary>Source DockedBar: the bar padded 8 and the gutter on the page colour.</summary>
    internal static Surface DockedBar(string key, Element[] rows, NextStyle style, double spacing = 8,
        double vertical = 8, string fill = NextRoles.Page)
    {
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        return new Surface(key)
        {
            Spacing = spacing,
            FlexibleWidth = true,
            Alignment = "leading",
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = fill,
            FillDark = fill,
            Children = rows,
        };
    }

    /// <summary>Source MessageBanners: errors and warnings on their alert surfaces, with an optional Dismiss.</summary>
    internal static Element? Banners(string key, string rowPrefix, IReadOnlyList<NativeMessage> banners,
        NextStyle style, Action? dismiss = null, string dismissId = "", string dismissLabel = "")
    {
        if (banners.Count == 0)
            return null;
        var rows = new List<Element>();
        for (var index = 0; index < banners.Count; index++)
            rows.Add(style.InlineMessage(banners.Count == 1 && dismiss is null ? rowPrefix : $"{rowPrefix}.{index}",
                banners[index].Format(Text), banners[index].Kind, Text, compact: true));
        // Source MessageBanners puts NativeMessageAccess.Banner on the outer element in both shapes.
        if (dismiss is null)
            return new Surface(NativeMessageAccess.Banner) { Spacing = 6, FlexibleWidth = true, Children = [.. rows] };
        var stack = new Surface(key) { Spacing = 6, FlexibleWidth = true, Children = [.. rows] };
        return new Surface(NativeMessageAccess.Banner)
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            Children =
            [
                stack,
                new Button(dismissId)
                {
                    Style = "plain",
                    AccessibilityText = dismissLabel,
                    Action = dismiss,
                    Children = [new Symbol(dismissId + ".symbol") { Name = "xmark", ImageScale = NextStyle.SourceImageScale }],
                },
            ],
        };
    }

    /// <summary>Source loading state: the spinner and the loading line.</summary>
    internal static IEnumerable<Element> Loading(string id, string message, NextStyle style)
    {
        // The reference build draws the spinner and one message at the leading edge.
        yield return new Surface(id + ".frame")
        {
            Spacing = 8,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children =
            [
                new Progress(id) { Title = string.Empty, AccessibilityText = message },
                style.Text(id + ".text", message, SourceTextRole.Body1, NextTextTone.Secondary),
            ],
        };
    }
}
