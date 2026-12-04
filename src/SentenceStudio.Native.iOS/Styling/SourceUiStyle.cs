using Microsoft.SwiftUI;
using System.Runtime.CompilerServices;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.Styling;

internal enum SourceTextTone
{
    Body, Secondary, Tertiary, Primary, OnPrimary, PlainCard, Success, Danger
}

internal enum SourceButtonRole
{
    Primary, FilledSecondary, OutlineSecondary, BootstrapLoginPrimary,
    BootstrapSuccessOutlineSmall
}

internal sealed class SourceUiStyle(SourceUiAppearance appearance, double viewportWidth)
{
    private sealed class TextRoleTag(
        SourceTextRole role, bool sourceHeading, bool strongElement)
    {
        internal SourceTextRole Role { get; } = role;
        internal bool SourceHeading { get; } = sourceHeading;
        internal bool StrongElement { get; } = strongElement;
    }

    private static readonly ConditionalWeakTable<SwiftView, TextRoleTag> TypedNodes = new();

    internal SourceUiAppearance Appearance => appearance;
    internal double ViewportWidth { get; set; } = viewportWidth;

    /// <summary>The system text size the scene last reported (OnViewportChanged).</summary>
    internal SwiftDynamicTypeSize DynamicType { get; set; } = SwiftDynamicTypeSize.Large;

    /// <summary>How much larger than the default body text renders: system size times the app's text size.</summary>
    internal double TextScale =>
        SourceUiLayout.DynamicTypeScale((int)DynamicType) * appearance.Selection.FontScale;

    internal SwiftView Text(SwiftView view, SourceTextRole role,
        SourceTextTone tone = SourceTextTone.Body,
        bool sourceHeading = false, bool strongElement = false)
    {
        var metrics = SourceUiTypography.For(
            role, ViewportWidth, appearance.Selection.FontScale,
            appearance.Selection.ThemeId);
        var color = tone switch
        {
            SourceTextTone.Secondary => appearance.SecondaryText,
            SourceTextTone.Tertiary => appearance.TertiaryText,
            SourceTextTone.Primary => appearance.PrimaryText,
            SourceTextTone.OnPrimary => appearance.OnPrimary,
            SourceTextTone.PlainCard => appearance.PlainCardText,
            SourceTextTone.Success => appearance.Success,
            SourceTextTone.Danger => appearance.Danger,
            _ => appearance.Text
        };
        TypedNodes.Remove(view);
        TypedNodes.Add(view, new TextRoleTag(role, sourceHeading, strongElement));
        return view.WithTypography(metrics.Size,
                appearance.FontWeight(metrics.Weight, sourceHeading, strongElement),
                metrics.LineHeight,
                appearance.FontPostScriptName(metrics.Weight,
                    sourceHeading, strongElement))
            .WithForegroundColor(color.Light, color.Dark);
    }

    internal static void RefreshTypography(
        SwiftView view, SourceUiAppearance appearance, double viewportWidth)
    {
        if (TypedNodes.TryGetValue(view, out var tag))
        {
            var metrics = SourceUiTypography.For(
                tag.Role, viewportWidth, appearance.Selection.FontScale,
                appearance.Selection.ThemeId);
            view.WithTypography(metrics.Size,
                appearance.FontWeight(metrics.Weight, tag.SourceHeading, tag.StrongElement),
                metrics.LineHeight,
                appearance.FontPostScriptName(metrics.Weight,
                    tag.SourceHeading, tag.StrongElement));
        }
        foreach (var child in view.Children)
            RefreshTypography(child, appearance, viewportWidth);
    }

    internal SwiftView Page(SwiftView view) =>
        view.WithForegroundColor(appearance.Text.Light, appearance.Text.Dark)
            .WithBackgroundColor(appearance.BodyBackground.Light,
                appearance.BodyBackground.Dark)
            .WithTintColor(appearance.PrimaryText.Light, appearance.PrimaryText.Dark);

    /// <summary>
    /// Source activity-input-bar: the controls docked under an activity's content
    /// (Views.BottomInset), with the page gutter and the page background.
    /// </summary>
    internal SwiftView DockedBar(SwiftView content)
    {
        var gutter = SourceUiLayout.PageGutter(ViewportWidth);
        return content
            .WithPadding(8, gutter, 8, gutter)
            .WithFlexibleWidth()
            .WithBackgroundColor(Appearance.BodyBackground.Light, Appearance.BodyBackground.Dark);
    }

    internal SwiftView GroupedForm(SwiftView form) =>
        Page(form.WithNativeListColors(
            appearance.BodyBackground.Light, appearance.BodyBackground.Dark,
            appearance.CardSurface.Light, appearance.CardSurface.Dark));

    internal SwiftView ThemedList(SwiftView list) =>
        Page(list.WithNativeListColors(
            appearance.BodyBackground.Light, appearance.BodyBackground.Dark,
            appearance.ListRowSurface.Light, appearance.ListRowSurface.Dark));

    internal SwiftView Card(SwiftView view, bool elevated = false,
        double? maxWidth = null, double radius = 16)
    {
        var surface = elevated ? appearance.ElevatedSurface : appearance.CardSurface;
        view.WithFlexibleWidth(maxWidth,
                maxWidth is null ? SwiftHorizontalAlignment.Leading
                    : SwiftHorizontalAlignment.Center)
            .WithRoundedSurface(surface.Light, surface.Dark, radius);
        if (elevated)
            view.WithShadow("#000000", "#000000", 15, 0.15, 4);
        return view;
    }

    internal SwiftView BorderedCard(SwiftView view, double? maxWidth = null,
        double radius = 16) =>
        view.WithFlexibleWidth(maxWidth,
                maxWidth is null ? SwiftHorizontalAlignment.Leading
                    : SwiftHorizontalAlignment.Center)
            .WithRoundedSurface(appearance.ListRowSurface.Light,
                appearance.ListRowSurface.Dark, radius,
                appearance.Border.Light, appearance.Border.Dark, 1);

    internal SwiftView Alert(SwiftView text, bool success, bool compact = false) =>
        Alert(text, success ? NativeMessageKind.Success : NativeMessageKind.Error, compact);

    internal SwiftView InfoAlert(SwiftView content, bool compact = false) =>
        Alert(content, NativeMessageKind.Info, compact);

    /// <summary>
    /// The theme's alert surface for one kind of message: the web's Bootstrap alert tokens
    /// (subtle fill, emphasis text, subtle border) for the selected theme and mode.
    /// </summary>
    internal SwiftView Alert(SwiftView content, NativeMessageKind kind, bool compact = false)
    {
        var (fill, foreground, border) = AlertColors(kind);
        var verticalPadding = compact ? 8 : 16;
        return content.WithForegroundColor(foreground.Light, foreground.Dark)
            .WithPadding(verticalPadding, 16, verticalPadding, 16)
            .WithFlexibleWidth()
            .WithRoundedSurface(fill.Light, fill.Dark, appearance.BootstrapRadius,
                border.Light, border.Dark, 1);
    }

    internal (SourceColorPair Fill, SourceColorPair Text, SourceColorPair Border) AlertColors(
        NativeMessageKind kind) => kind switch
    {
        NativeMessageKind.Success => (appearance.SuccessAlertFill,
            appearance.SuccessAlertText, appearance.SuccessAlertBorder),
        NativeMessageKind.Info => (appearance.InfoAlertFill,
            appearance.InfoAlertText, appearance.InfoAlertBorder),
        NativeMessageKind.Warning => (appearance.WarningAlertFill,
            appearance.WarningAlertText, appearance.WarningAlertBorder),
        _ => (appearance.DangerAlertFill,
            appearance.DangerAlertText, appearance.DangerAlertBorder)
    };

    internal SwiftView PrimaryButton(string title, Action action,
        bool fullWidth = false,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None) =>
        SourceButton(Views.Text(title), action, SourceButtonRole.Primary,
            fullWidth: fullWidth, groupPosition: groupPosition);

    internal SwiftView SecondaryButton(string title, Action action,
        bool fullWidth = false,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None) =>
        SourceButton(Views.Text(title), action, SourceButtonRole.FilledSecondary,
            fullWidth: fullWidth, groupPosition: groupPosition);

    internal SwiftView OutlineButton(SwiftView label, Action action,
        bool fullWidth = false,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None) =>
        SourceButton(SizeGlyphsBesideTitle(label), action, SourceButtonRole.OutlineSecondary,
            fullWidth: fullWidth, verticalPadding: 6, horizontalPadding: 16,
            groupPosition: groupPosition);

    /// <summary>A source-styled button with a custom (icon or icon+text) label.</summary>
    internal SwiftView LabelButton(SwiftView label, Action action, SourceButtonRole role,
        double? horizontalPadding = null, bool fullWidth = false,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None) =>
        SourceButton(SizeGlyphsBesideTitle(label), action, role, fullWidth: fullWidth,
            horizontalPadding: horizontalPadding, groupPosition: groupPosition);

    internal SwiftView QuizPrimaryButton(string title, string symbol, Action action,
        bool leadingSymbol = false)
    {
        // Source puts the symbol after the title. Issue 260: Submit's checkmark leads, like
        // the checkmark of "I was correct", which shares its row during a correction.
        var label = leadingSymbol
            ? Views.HStack(Views.Image(symbol), Views.Text(title))
            : Views.HStack(Views.Text(title), Views.Image(symbol));
        label.Spacing = 4;
        // Source gives the label 48 points on each side. Issue 365: at the system's
        // accessibility text sizes that padding alone can make the button wider than a phone,
        // and then its label wraps (Submit broke inside the word) while 96 points beside it
        // stay empty. There the button keeps what an ordinary button keeps (SourceButton's
        // own padding), so the label has the room.
        return DynamicType >= SwiftDynamicTypeSize.Accessibility1
            ? SourceButton(label, action, SourceButtonRole.Primary)
            : SourceButton(label, action, SourceButtonRole.Primary,
                horizontalPadding: 48);
    }

    internal SwiftView QuizPromptIconButton(
        string symbol, Action action, string name, string accessibilityIdentifier)
    {
        var fill = appearance.BootstrapOutlineSecondaryFill;
        var border = appearance.BootstrapButtonBorder;
        var foreground = appearance.SecondaryText;
        return Views.Button(Views.Image(symbol)
                .WithFixedSymbolSize(
                    SourceUiLayout.QuizPromptSymbolBaseSize * appearance.Selection.FontScale)
                .WithForegroundColor(foreground.Light, foreground.Dark), action)
            .WithButtonAppearance(fill?.Light, fill?.Dark,
                border.Light, border.Dark, SourceUiLayout.QuizPromptButtonDiameter / 2)
            .WithButtonBorderWidth(appearance.BootstrapBaseButtonBorderWidth)
            .WithButtonCircle(SourceUiLayout.QuizPromptButtonDiameter)
            .WithAccessibilityLabel(name)
            .WithAccessibilityIdentifier(accessibilityIdentifier);
    }

    /// <param name="fillsWidth">
    /// True (the default): the link fills the width it is given and its label is centred in
    /// it, for a link with a row to itself. False: the link is as wide as its glyph and
    /// title and sits at the leading edge, for a link that shares its row (issue 335: two
    /// links that each filled half a row had their titles wrapped). Outside the two themes
    /// that draw a border around it, it then has no side padding either, so that its glyph
    /// lines up with the text above it.
    /// </param>
    internal SwiftView TextLinkButton(string title, string symbol, Action action,
        string accessibilityIdentifier, bool fillsWidth = true)
    {
        var sourceClass = appearance.Selection.ThemeId is "brite" or "sketchy";
        var metrics = SourceUiTypography.For(SourceTextRole.Button,
            ViewportWidth, appearance.Selection.FontScale, appearance.Selection.ThemeId);
        // The glyph is drawn at the title's font size, not in the large image scale an image
        // takes from the label's font: there a tall glyph (doc.on.doc) outgrew the title's
        // line at the largest text size, and that link was 6 points higher than the others
        // (issue 394).
        var label = Views.HStack(
                Views.Image(symbol).WithFixedSymbolSize(metrics.Size),
                Views.Text(title).WithUnderline(
                    appearance.Selection.ThemeId != "sketchy"))
            .WithTypography(metrics.Size, appearance.FontWeight(metrics.Weight),
                metrics.LineHeight, appearance.FontPostScriptName(metrics.Weight))
            .WithForegroundColor(appearance.TertiaryText.Light,
                appearance.TertiaryText.Dark)
            .WithPadding(6, 16, 6, 16)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
        if (!sourceClass && fillsWidth)
            label.WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
        else if (!sourceClass)
            label.WithPadding(6, 0, 6, 0);
        label.Spacing = 4;
        var button = Views.Button(label, action)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight)
            .WithAccessibilityIdentifier(accessibilityIdentifier);
        if (appearance.Selection.ThemeId == "brite")
        {
            var border = appearance.BootstrapButtonBorder;
            button.WithButtonAppearance(null, null,
                    border.Light, border.Dark, appearance.BootstrapSmallButtonRadius)
                .WithButtonBorderWidth(appearance.BootstrapBaseButtonBorderWidth);
            WithBriteHardShadow(button);
        }
        else if (appearance.Selection.ThemeId == "sketchy")
        {
            button.WithButtonAppearance(null, null, null, null,
                    appearance.BootstrapSmallButtonRadius)
                .WithButtonBorderWidth(appearance.BootstrapBaseButtonBorderWidth);
            WithSketchyBootstrapCorners(button);
        }
        return sourceClass
            ? Views.HStack(button).WithFlexibleWidth(
                alignment: fillsWidth ? SwiftHorizontalAlignment.Center
                    : SwiftHorizontalAlignment.Leading)
            : button.WithFlexibleWidth();
    }

    internal SwiftView ResourceViewModeButton(
        string symbol, string name, bool selected, Action action,
        SourceButtonGroupPosition groupPosition)
    {
        var label = Views.Image(symbol)
            .WithPadding(4,
                appearance.BootstrapSmallButtonHorizontalPadding(ViewportWidth),
                4, appearance.BootstrapSmallButtonHorizontalPadding(ViewportWidth))
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
        var button = Views.Button(label, action)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight)
            .WithAccessibilityLabel(name);
        button.Text = name;
        return UpdateResourceViewModeButton(button, selected, groupPosition);
    }

    internal SwiftView UpdateResourceViewModeButton(
        SwiftView button, bool selected, SourceButtonGroupPosition groupPosition)
    {
        SourceColorPair? fill = selected ? appearance.BootstrapSecondary
            : appearance.BootstrapOutlineSecondaryFill;
        var color = selected ? appearance.OnBootstrapSecondary : appearance.SecondaryText;
        var border = selected && appearance.Selection.ThemeId != "brite"
            ? appearance.BootstrapSecondary : appearance.BootstrapButtonBorder;
        button.Children[0].WithForegroundColor(color.Light, color.Dark);
        button.WithButtonAppearance(fill?.Light, fill?.Dark,
                border.Light, border.Dark, appearance.BootstrapSmallButtonRadius)
            .WithAccessibilitySelected(selected);
        if (appearance.BootstrapBaseButtonBorderWidth != 1)
            button.WithButtonBorderWidth(appearance.BootstrapBaseButtonBorderWidth);
        if (groupPosition == SourceButtonGroupPosition.None)
            WithSketchyBootstrapCorners(button);
        else
            WithGroupCorners(button, SourceButtonGroupClass.Small, groupPosition);
        if (selected)
            WithBriteHardShadow(button);
        else if (appearance.Selection.ThemeId == "brite")
            button.WithShadow("#000000", "#000000", 0, 0)
                .WithButtonShadowOffsetX(0);
        return button;
    }

    internal SwiftView FullWidthPrimaryButton(string label, Action action)
        => SourceButton(Views.Text(label), action, SourceButtonRole.Primary,
            fullWidth: true, verticalPadding: 6, horizontalPadding: 16);

    internal SwiftView BootstrapLoginButton(string label, Action action, bool enabled)
    {
        var button = SourceButton(Views.Text(label), action,
            SourceButtonRole.BootstrapLoginPrimary,
            fullWidth: true, verticalPadding: 6, horizontalPadding: 16);
        SetBootstrapLoginAvailability(button, appearance, enabled);
        return button;
    }

    internal static void SetBootstrapLoginAvailability(
        SwiftView button, SourceUiAppearance appearance, bool enabled)
    {
        button.IsEnabled = enabled;
        if (appearance.Selection.ThemeId is not ("brite" or "sketchy"))
            return;

        var fill = enabled
            ? appearance.BootstrapPrimaryFill : appearance.BootstrapPrimaryDisabledFill;
        var border = enabled
            ? appearance.BootstrapPrimaryBorder : appearance.BootstrapPrimaryDisabledBorder;
        button.WithButtonAppearance(fill.Light, fill.Dark,
            border.Light, border.Dark, appearance.BootstrapRadius, 0.65);
    }

    internal static void SetCustomButtonAvailability(
        SwiftView button, SourceUiAppearance appearance,
        SourceButtonRole role, bool enabled,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None)
    {
        if (role is not (SourceButtonRole.Primary or SourceButtonRole.FilledSecondary))
            throw new ArgumentOutOfRangeException(nameof(role));

        button.IsEnabled = enabled;
        // The source .btn-group .btn-ss-primary important declarations win over
        // .btn:disabled; ungrouped primary and every secondary do not have that override.
        var keepsGroupPrimary = !enabled && role == SourceButtonRole.Primary
            && groupPosition != SourceButtonGroupPosition.None;
        var usesEnabledColors = enabled || keepsGroupPrimary;
        // Ungrouped disabled custom buttons compute clear fill and currentColor
        // stroke/ink because the source never declares their disabled CSS variables.
        var fill = usesEnabledColors
            ? role == SourceButtonRole.Primary
                ? appearance.Primary : appearance.CardSurface
            : (SourceColorPair?)null;
        var border = usesEnabledColors
            ? role == SourceButtonRole.Primary
                ? appearance.Primary : appearance.BootstrapButtonBorder
            : appearance.Text;
        var foreground = usesEnabledColors
            ? role == SourceButtonRole.Primary
                ? appearance.OnPrimary : appearance.Text
            : appearance.Text;
        button.Children[0].WithForegroundColor(foreground.Light, foreground.Dark);
        button.WithButtonAppearance(fill?.Light, fill?.Dark,
            border.Light, border.Dark, appearance.BootstrapRadius, 0.65);
    }

    internal SwiftView SuccessOutlineSmallButton(SwiftView label, Action action)
        => SourceButton(label, action, SourceButtonRole.BootstrapSuccessOutlineSmall,
            verticalPadding: 4,
            horizontalPadding: appearance.BootstrapSmallButtonHorizontalPadding(ViewportWidth));

    internal SwiftView WithSketchyBootstrapCorners(SwiftView button)
    {
        if (appearance.Selection.ThemeId == "sketchy")
            button.WithButtonEllipticalCornerRadii(
                255, 25, 25, 225, 225, 25, 25, 255);
        return button;
    }

    private SwiftView WithGroupCorners(SwiftView button,
        SourceButtonGroupClass buttonClass, SourceButtonGroupPosition position)
    {
        var corners = appearance.GroupCorners(buttonClass, position);
        return button.WithButtonEllipticalCornerRadii(
            corners.TopLeftX, corners.TopLeftY, corners.TopRightX, corners.TopRightY,
            corners.BottomRightX, corners.BottomRightY,
            corners.BottomLeftX, corners.BottomLeftY);
    }

    private SwiftView WithBriteHardShadow(SwiftView button)
    {
        if (appearance.Selection.ThemeId == "brite")
            button.WithShadow("#000000", "#000000", 0, 1, 3)
                .WithButtonShadowOffsetX(3);
        return button;
    }

    private SwiftView SourceButton(SwiftView label, Action action,
        SourceButtonRole role, bool fullWidth = false, double verticalPadding = 10,
        double? horizontalPadding = null,
        SourceButtonGroupPosition groupPosition = SourceButtonGroupPosition.None)
    {
        SourceColorPair? fill = role switch
        {
            SourceButtonRole.Primary => appearance.Primary,
            SourceButtonRole.FilledSecondary => appearance.CardSurface,
            SourceButtonRole.BootstrapLoginPrimary => appearance.BootstrapPrimaryFill,
            SourceButtonRole.OutlineSecondary => appearance.BootstrapOutlineSecondaryFill,
            SourceButtonRole.BootstrapSuccessOutlineSmall =>
                appearance.BootstrapSuccessOutlineFill,
            _ => null
        };
        var border = role switch
        {
            SourceButtonRole.Primary => appearance.Primary,
            SourceButtonRole.BootstrapLoginPrimary => appearance.BootstrapPrimaryBorder,
            SourceButtonRole.BootstrapSuccessOutlineSmall =>
                appearance.BootstrapSuccessOutlineBorder,
            SourceButtonRole.FilledSecondary or SourceButtonRole.OutlineSecondary =>
                appearance.BootstrapButtonBorder,
            _ => appearance.Border
        };
        var foreground = role switch
        {
            SourceButtonRole.Primary => appearance.OnPrimary,
            SourceButtonRole.OutlineSecondary => appearance.SecondaryText,
            SourceButtonRole.BootstrapLoginPrimary =>
                appearance.BootstrapPrimaryForeground,
            SourceButtonRole.BootstrapSuccessOutlineSmall =>
                appearance.BootstrapSuccessOutlineForeground,
            _ => appearance.Text
        };
        var radius = role == SourceButtonRole.BootstrapSuccessOutlineSmall
            ? appearance.BootstrapSmallButtonRadius : appearance.BootstrapRadius;
        var metrics = SourceUiTypography.For(SourceTextRole.Button,
            ViewportWidth, appearance.Selection.FontScale, appearance.Selection.ThemeId);
        var paddingX = horizontalPadding
            ?? SourceUiAppearance.BootstrapCustomButtonHorizontalPadding(ViewportWidth);
        label.WithTypography(metrics.Size, appearance.FontWeight(metrics.Weight),
                metrics.LineHeight, appearance.FontPostScriptName(metrics.Weight))
            .WithForegroundColor(foreground.Light, foreground.Dark)
            .WithPadding(verticalPadding, paddingX, verticalPadding, paddingX)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
        if (fullWidth)
            label.WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
        var button = Views.Button(label, action)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithButtonAppearance(fill?.Light, fill?.Dark,
                border.Light, border.Dark, radius, 0.65)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
        var borderWidth = role == SourceButtonRole.BootstrapSuccessOutlineSmall
            ? appearance.BootstrapSuccessOutlineBorderWidth
            : appearance.BootstrapBaseButtonBorderWidth;
        if (borderWidth != 1)
            button.WithButtonBorderWidth(borderWidth);
        if (role is SourceButtonRole.OutlineSecondary
            or SourceButtonRole.BootstrapLoginPrimary
            or SourceButtonRole.BootstrapSuccessOutlineSmall)
            WithSketchyBootstrapCorners(button);
        if (groupPosition != SourceButtonGroupPosition.None)
            WithGroupCorners(button,
                role == SourceButtonRole.OutlineSecondary
                    ? SourceButtonGroupClass.Outline : SourceButtonGroupClass.Custom,
                groupPosition);
        if (role is SourceButtonRole.Primary
            or SourceButtonRole.FilledSecondary
            or SourceButtonRole.BootstrapLoginPrimary)
            WithBriteHardShadow(button);
        return fullWidth ? button.WithFlexibleWidth() : button;
    }

    /// <summary>
    /// For the labels handed to <see cref="OutlineButton"/> and <see cref="LabelButton"/>: a
    /// glyph that shares the label's row with its title is drawn at the title's font size. A
    /// bare image takes the large image scale of the label's font, and there a tall glyph is
    /// higher than the title's line and raises the button: at the largest text size Preview
    /// vocabulary (square.stack) was 49 points high where its title needs 44, and the diary's
    /// Save (square.and.arrow.down) 55 where it needs 52 (issue 478, as issue 394 found for
    /// <see cref="TextLinkButton"/>). A label that is a glyph alone keeps its size. The size
    /// is set on every glyph in the row, so such a row does not size its own glyphs. The
    /// quiz's buttons (<see cref="QuizPrimaryButton"/>, <see cref="SuccessOutlineSmallButton"/>)
    /// are not raised by the glyphs they have and keep them as they were: their widths are
    /// what the quiz's row was measured with (issues 334 and 365).
    /// </summary>
    private SwiftView SizeGlyphsBesideTitle(SwiftView label)
    {
        if (label.Kind != "hstack" || label.Children.Count < 2)
            return label;
        var fontSize = SourceUiTypography.For(SourceTextRole.Button,
            ViewportWidth, appearance.Selection.FontScale, appearance.Selection.ThemeId).Size;
        foreach (var part in label.Children)
            if (part.Kind == "image")
                part.WithFixedSymbolSize(fontSize);
        return label;
    }

    internal SwiftView Input(SwiftView field)
    {
        var metrics = SourceUiTypography.For(
            SourceTextRole.Input, ViewportWidth, appearance.Selection.FontScale,
            appearance.Selection.ThemeId);
        TypedNodes.Remove(field);
        TypedNodes.Add(field, new TextRoleTag(SourceTextRole.Input,
            sourceHeading: false, strongElement: false));
        return field.WithTypography(metrics.Size, appearance.FontWeight(metrics.Weight),
                metrics.LineHeight, appearance.FontPostScriptName(metrics.Weight))
            .WithForegroundColor(appearance.Text.Light, appearance.Text.Dark)
            .WithPadding(8, 12, 8, 12)
            .WithRoundedSurface(appearance.BodyBackground.Light,
                appearance.BodyBackground.Dark, appearance.BootstrapRadius,
                appearance.Border.Light, appearance.Border.Dark, 1)
            .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
    }

    internal SwiftView TextInput(SwiftView field) =>
        Input(field.WithPlaceholderColor(
            appearance.TertiaryText.Light, appearance.TertiaryText.Dark));

    /// <summary>Height of a Messages-style composer: the capsule and its round buttons.</summary>
    internal const double ComposerHeight = 40;

    /// <summary>
    /// A text field inside a Messages-style composer capsule: input typography and colors only;
    /// <see cref="ComposerCapsule"/> draws the surface around the field and its inline buttons.
    /// </summary>
    internal SwiftView ComposerField(SwiftView field)
    {
        var metrics = SourceUiTypography.For(
            SourceTextRole.Input, ViewportWidth, appearance.Selection.FontScale,
            appearance.Selection.ThemeId);
        TypedNodes.Remove(field);
        TypedNodes.Add(field, new TextRoleTag(SourceTextRole.Input,
            sourceHeading: false, strongElement: false));
        return field.WithPlaceholderColor(appearance.TertiaryText.Light, appearance.TertiaryText.Dark)
            .WithTypography(metrics.Size, appearance.FontWeight(metrics.Weight),
                metrics.LineHeight, appearance.FontPostScriptName(metrics.Weight))
            .WithForegroundColor(appearance.Text.Light, appearance.Text.Dark);
    }

    /// <summary>The rounded capsule of a Messages-style composer (field plus inline buttons).</summary>
    internal SwiftView ComposerCapsule(SwiftView content) =>
        content.WithPadding(4, 14, 4, 8)
            .WithMinimumHeight(ComposerHeight)
            .WithRoundedSurface(appearance.CardSurface.Light, appearance.CardSurface.Dark,
                ComposerHeight / 2, appearance.Border.Light, appearance.Border.Dark, 1);

    /// <summary>A round icon button beside a composer capsule (the place of Messages' plus button).</summary>
    internal SwiftView ComposerIconButton(string symbol, Action action, string name, string accessibilityIdentifier) =>
        Views.Button(Views.Image(symbol)
                .WithFixedSymbolSize(17 * appearance.Selection.FontScale)
                .WithForegroundColor(appearance.Text.Light, appearance.Text.Dark), action)
            .WithButtonAppearance(appearance.CardSurface.Light, appearance.CardSurface.Dark,
                appearance.Border.Light, appearance.Border.Dark, ComposerHeight / 2)
            .WithButtonBorderWidth(1)
            .WithButtonCircle(ComposerHeight)
            .WithAccessibilityLabel(name)
            .WithAccessibilityIdentifier(accessibilityIdentifier);

    internal SwiftView Progress(SwiftView progress, bool completion)
    {
        var tint = completion ? appearance.Success : appearance.Primary;
        return progress.WithTintColor(tint.Light, tint.Dark)
            .WithProgressTrackColor(appearance.ProgressTrack.Light,
                appearance.ProgressTrack.Dark)
            .WithFlexibleWidth();
    }
}
