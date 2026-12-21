using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// Parts the slice 8B activity pages share: the scrolling page, the summary stat, the stats card,
// the previous / position / next row and the busy Grade button.
internal static class ActivityParts
{
    private static string Text(string key) => AppController.Text(key);

    /// <summary>
    /// Source activity page: Scroll(VStack padded 16 and the gutter, PageGap apart). maxWidth caps
    /// the padded column (padding is inside the cap).
    /// </summary>
    internal static Scroll Page(string key, string contentKey, string title, IEnumerable<Element> items,
        AppStyle style, bool centered = false, double maxWidth = 0, Action? clearFocus = null)
    {
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        var page = new Scroll(key)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            // A drag closes the keyboard as the page scrolls.
            ScrollDismissesKeyboard = "interactively",
            Title = title,
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface(contentKey)
                {
                    Spacing = LayoutMetrics.PageGap,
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
        return clearFocus is null ? page : ClearsFocus(page, clearFocus);
    }

    /// <summary>
    /// Plain SwiftUI <c>.contentShape(Rectangle()).onTapGesture { focus = nil }</c>: a tap on the page
    /// outside a control clears the field focus, so the keyboard closes (the released app does this).
    /// </summary>
    internal static T ClearsFocus<T>(T page, Action clearFocus) where T : Element =>
        page.ContentShape(Shape.Rectangle).OnTapGesture(clearFocus);

    /// <summary>Source Stat: the value in Title2 in its colour over the Small secondary label.</summary>
    internal static Surface Stat(string id, string value, string label, ColorPair color, AppStyle style,
        double spacing = 2) => new(id)
    {
        Spacing = spacing,
        Alignment = "center",
        AccessibilityText = $"{label} {value}",
        Children =
        [
            style.Text(id + ".value", value, TextRole.Title2, color: color),
            style.Text(id + ".label", label, TextRole.Small, AppTextTone.Secondary),
        ],
    };

    /// <summary>
    /// Source style.Card(stats, maxWidth): the card is as wide as the page up to maxWidth,
    /// centred, with the stats row centred in it.
    /// </summary>
    internal static Surface StatsCard(string key, Element[] stats, double statSpacing, double padding,
        double maxWidth) =>
        AppStyle.CenteredRow(key + ".frame", new Surface(key)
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
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children =
            [
                new Surface(key + ".row") { Axis = "horizontal", Spacing = statSpacing, Children = stats },
            ],
        });

    /// <summary>Source summary heading: the symbol and the Title1 heading, centred.</summary>
    internal static Surface Heading(string key, string symbol, string title, AppStyle style,
        ColorPair? symbolRole = null) =>
        AppStyle.CenteredRow(key + ".frame", new Surface(key)
        {
            Axis = "horizontal",
            Spacing = 8,
            Alignment = "center",
            Children =
            [
                AppStyle.Glyph(key + ".icon", symbol, symbolRole ?? AppColors.Text, imageScale: AppStyle.SourceImageScale),
                style.Text(key + ".text", title, TextRole.Title1, heading: true),
            ],
        });

    /// <summary>
    /// Source navigation row: chevron.left, "i / total" in Body2 secondary centred, chevron.right.
    /// </summary>
    internal static Surface Navigator(string key, string previousId, string positionId, string nextId,
        int index, int total, bool canPrevious, bool canNext, Action previous, Action next, AppStyle style,
        bool bordered)
    {
        // A plain button takes taps only on its label, and a frame outside it does not widen that,
        // so the chevron's label is framed to the full touch target inside the button, the glyph
        // kept at the outer edge where it was (issue 890).
        ActionButton Chevron(string id, string symbol, string label, bool enabled, Action action, string edge) => new(id)
        {
            Title = string.Empty,
            Symbol = symbol,
            ImageScale = AppStyle.SourceImageScale,
            Style = bordered ? "bordered" : "plain",
            IsEnabled = enabled,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            AccessibilityText = label,
            Action = action,
            Children = bordered ? [] :
            [
                new Symbol(id + ".label") { Name = symbol, AccessibilityText = label }
                    .Frame(minWidth: LayoutMetrics.MinimumTouchHeight, minHeight: LayoutMetrics.MinimumTouchHeight,
                        alignment: AppPalette.FrameAlignment(edge))
                    .ContentShape(Shape.Rectangle),
            ],
        };
        return new Surface(key)
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                Chevron(previousId, "chevron.left", Text("Common_Previous"), canPrevious, previous, "leading"),
                new Surface(positionId + ".frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children =
                    [
                        style.Text(positionId, string.Format(CultureInfo.CurrentCulture, "{0} / {1}",
                            index + 1, total), TextRole.Body2, AppTextTone.Secondary),
                    ],
                },
                Chevron(nextId, "chevron.right", Text("Common_Next"), canNext, next, "trailing"),
            ],
        };
    }

    /// <summary>Source: while grading, Grade is the disabled custom button with only a spinner in it.</summary>
    internal static Surface BusyButton(string id, string label, AppStyle style) => new(id)
    {
        MinHeight = LayoutMetrics.MinimumTouchHeight,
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
    internal static Surface Score(string id, double value, string label, AppStyle style)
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
                style.Text(id + ".value", percent, TextRole.Body2Strong, color: color),
                style.Text(id + ".label", label, TextRole.Small, AppTextTone.Secondary),
            ],
        };
    }

    /// <summary>Source empty state: the message, then Go Back.</summary>
    internal static IEnumerable<Element> EmptyOrError(bool empty, string id, string message, string backId,
        Action back, AppStyle style)
    {
        yield return empty
            ? style.Text(id, message, TextRole.Body1, AppTextTone.Secondary)
            : style.InlineMessage(id, message, NativeMessageKind.Error, Text);
        yield return style.Button(backId, Text("Common_GoBack"), back, AppButtonRole.Secondary);
    }

    /// <summary>
    /// Source answer field: the tertiary placeholder, Korean speech, the focus binding and
    /// Return-key submit that also closes the keyboard (source OnSubmit).
    /// </summary>
    internal static TextField Field(string id, string placeholder, string value, Action<string> changed,
        Action submit, bool enabled, bool focused, Action<bool> focusChanged, string speechLanguage = "ko-KR") =>
        new(id)
        {
            LineHeight = AppStyle.InputLineHeight,
            Placeholder = placeholder,
            AccessibilityText = placeholder,
            Value = value,
            IsEnabled = enabled,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            SpeechLanguage = speechLanguage,
            Focused = focused,
            FocusChanged = focusChanged,
            SubmitBehavior = "dismiss",
            Submitted = _ => submit(),
            Changed = changed,
        };

    /// <summary>Source DockedBar: the bar padded 8 and the gutter on the page colour.</summary>
    internal static Surface DockedBar(string key, Element[] rows, AppStyle style, double spacing = 8,
        double vertical = 8, ColorPair? fill = null)
    {
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        return new Surface(key)
        {
            Spacing = spacing,
            FlexibleWidth = true,
            Alignment = "leading",
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = (fill ?? AppColors.Page).Light,
            FillDark = (fill ?? AppColors.Page).Dark,
            Children = rows,
        };
    }

    /// <summary>Source MessageBanners: errors and warnings on their alert surfaces, with an optional Dismiss.</summary>
    internal static Element? Banners(string key, string rowPrefix, IReadOnlyList<NativeMessage> banners,
        AppStyle style, Action? dismiss = null, string dismissId = "", string dismissLabel = "")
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
                new ActionButton(dismissId)
                {
                    Style = "plain",
                    AccessibilityText = dismissLabel,
                    Action = dismiss,
                    // The released bridge label has .contentShape(Rectangle()) (SwiftUINode.swift:2368).
                    Children = [((Element)new AppSymbol(dismissId + ".symbol")
                    {
                        // Source Views.Image("xmark") inherits the page text colour (SourceUiMessages.cs:104).
                        Name = "xmark", ImageScale = AppStyle.SourceImageScale,
                        ColorLight = AppColors.Text.Light, ColorDark = AppColors.Text.Dark,
                    }).ContentShape(Shape.Rectangle)],
                },
            ],
        };
    }

    /// <summary>Source loading state: the spinner and the loading line.</summary>
    internal static IEnumerable<Element> Loading(string id, string message, AppStyle style)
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
                style.Text(id + ".text", message, TextRole.Body1, AppTextTone.Secondary),
            ],
        };
    }
}
