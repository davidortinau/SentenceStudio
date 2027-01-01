using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using ComposeButton = AndroidX.Compose.Button;

namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell
{
    private static Text Heading(string value, AndroidVisualPalette palette,
        int size = 28, Modifier? modifier = null) => new(value)
    {
        Modifier = modifier,
        Color = palette.Text,
        FontSize = palette.Sp(size),
        // The heading face is for large text (iOS ThemeAppearance.TakesHeadingFace).
        FontFamily = size >= 22 ? palette.HeadingFont : null,
        FontWeight = size >= 22 && palette.HeadingFont is not null ? FontWeight.ExtraBold : FontWeight.SemiBold,
    };

    // The palette on screen, for the filled buttons made where no palette is at hand.
    private static AndroidVisualPalette? _shownPalette;

    /// <summary>The shape of a button that does something; a field, a tile and a choice keep theirs.</summary>
    private static Shape ButtonShape => _shownPalette is { HasCapsules: true } ? Shape.RoundedPercent(50) : Shape.RoundedCorners(AndroidVisualTheme.ControlRadius);

    /// <summary>What a button is called.</summary>
    /// <param name="onPage">It has no fill and can be pressed, so its name is as the page's text.</param>
    private static Text ButtonName(string label, bool onPage = false)
    {
        var name = new Text(label);
        if (_shownPalette is not { HasCapsules: true } palette)
            return name;
        (name.FontWeight, name.FontSize) = (FontWeight.Bold, new Sp(AndroidVisualTheme.ReadableText));
        if (onPage)
            name.Color = palette.Text;
        return name;
    }

    /// <summary>A filled button in the theme's button colours: Material's primary is the text's.</summary>
    private static ComposableNode Filled(ComposeButton button) => new Composed(composer =>
    {
        if (_shownPalette is { } palette)
            // All four: the facade draws a colour that is left out as transparent. The disabled ones are
            // Material's own.
            button.Colors = composer.ButtonColors(containerColor: palette.Primary, contentColor: palette.OnPrimary,
                disabledContainerColor: palette.Text.WithOpacity(0.1f), disabledContentColor: palette.SecondaryText.WithOpacity(0.38f));
        return button;
    });

    private static Text Body(string value, AndroidVisualPalette palette,
        bool secondary = false, Modifier? modifier = null) => new(value)
    {
        Modifier = modifier,
        Color = secondary ? palette.SecondaryText : palette.Text,
        FontSize = palette.Sp(15),
    };

    private static ComposableNode Card(AndroidVisualPalette palette,
        string? automationId, params ComposableNode[] children)
    {
        var modifier = Modifier.FillMaxWidth().Padding(bottom: 12);
        if (automationId is not null)
            modifier = modifier.TestTag(automationId);
        var surface = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        var content = new Column(Arrangement.SpacedBy(8))
        {
            Modifier = Modifier.FillMaxWidth().Padding(AndroidVisualTheme.CardPadding),
        };
        foreach (var child in children)
            content.Add(child);
        surface.Add(content);
        return surface;
    }

    /// <summary>
    /// A screen's status or failure line as the themed message block (iOS AppStyle.InlineMessage):
    /// an error, a success, or otherwise information, with 12 below it.
    /// </summary>
    private static ComposableNode StatusAlert(string message,
        AndroidVisualPalette palette, bool error = false,
        string? automationId = null, bool success = false) =>
        MessageBlock(message,
            error ? SentenceStudio.Native.NativeMessageKind.Error
                : success ? SentenceStudio.Native.NativeMessageKind.Success
                : SentenceStudio.Native.NativeMessageKind.Info,
            palette, automationId, modifier: Modifier.FillMaxWidth().Padding(bottom: 12));

    private static ComposableNode Action(string label, string automationId,
        Action command, bool enabled, bool primary = true, bool fillWidth = true)
    {
        // fillWidth: false keeps the button at its label's width, for a FlowRow that puts
        // buttons side by side when they fit and one under another when they do not.
        var modifier = (fillWidth
                ? Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                : Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight))
            .TestTag(automationId)
            .Semantics(semantics => semantics.ContentDescription(label));
        if (!primary)
        {
            var secondary = new OutlinedButton(onClick: command, enabled: enabled)
            {
                Modifier = modifier,
                Shape = ButtonShape,
            };
            secondary.Add(ButtonName(label, onPage: enabled));
            return secondary;
        }
        var button = new ComposeButton(onClick: command, enabled: enabled)
        {
            Modifier = modifier,
            Shape = ButtonShape,
        };
        button.Add(ButtonName(label));
        return Filled(button);
    }

    /// <summary>A round button filled as <see cref="Filled"/>: the facade's FilledIconButton takes no colours.</summary>
    private static ComposableNode FilledIcon(Action command, bool enabled, Modifier modifier, Icon icon)
    {
        var round = new ComposeButton(onClick: command, enabled: enabled)
        {
            Modifier = modifier,
            Shape = Shape.Circle(),
            ContentPadding = new PaddingValues(0),
        };
        round.Add(icon);
        return Filled(round);
    }

    private ComposableNode ScreenHeader(string title, AndroidVisualPalette palette,
        bool back = false, string backAutomationId = "native.quiz.back")
    {
        var name = Heading(title, palette, 22, Modifier.Semantics(semantics => semantics.Heading()));
        // The bar keeps its height: in very large text a title grows a third, and its words stay whole.
        if (IsReadablePage && WindowFontScale > 1.35f)
            name.FontSize = new Sp(22 * 1.35f / WindowFontScale);
        var bar = new TopAppBar
        {
            Modifier = Modifier.FillMaxWidth().TestTag("native.screen.header"),
            Title = name,
        };
        _screenHeaderBar ??= bar; // the shell adds the Sam entry to it (WithSam)
        if (back)
        {
            var button = new IconButton(
                onClick: HandleBackAction, enabled: !Busy.Value)
            {
                Modifier = Modifier.TestTag(backAutomationId)
                    .Semantics(semantics => semantics.ContentDescription(Localize("Common_Back"))),
            };
            button.Add(new Icon(Icons.AutoMirrored.Default.ArrowBack,
                Localize("Common_Back"))
            {
                Modifier = Modifier.Size(24),
                Tint = palette.Text
            });
            bar.NavigationIcon = button;
        }
        return bar;
    }

    /// <summary>
    /// Compose popups (DropdownMenu, ModalBottomSheet) render in their own window
    /// with a separate semantics root that does not inherit the shell root's
    /// testTagsAsResourceId; republish it there so their test tags stay addressable.
    /// </summary>
    private static Modifier PopupWindowSemantics(Modifier modifier) =>
        modifier.Semantics(semantics => semantics.TestTagsAsResourceId(true));

    private static DropdownMenu PopupMenu(bool expanded, Action onDismissRequest) =>
        new(expanded, onDismissRequest)
        {
            Modifier = Modifier.Semantics(semantics => semantics.TestTagsAsResourceId(true)),
        };

    /// <summary>
    /// Study's header (iOS DashboardView.WithToolbar): the page's title (the language being
    /// studied, which switches it, heads the board and the start view), History
    /// (the practice log calendar) and Regenerate while a plan is shown. A forced sync is
    /// Settings' Sync now (the Captain removed Refresh from Study). Sign out moved to the
    /// Settings tab and the other destinations to the Library.
    /// </summary>
    private ComposableNode DashboardAppBar(AndroidVisualPalette palette)
    {
        var actions = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically);
        actions.Add(HeaderIconButton(Localize("Nav_History"), "native.study.history",
            OpenActivityLog, new Icon(Icons.Default.DateRange, null) { Modifier = Modifier.Size(24) }, palette));
        if (!Dashboard.IsNewUser || _preview)
        {
            if (Dashboard.Phase == NativePhase.Ready)
                actions.Add(HeaderIconButton(Localize(NativeText.Regenerate), "native.dashboard.regenerate",
                    RegeneratePlan, new Icon(Resource.Drawable.ic_auto_awesome, null) { Modifier = Modifier.Size(24) }, palette));
        }
        return new TopAppBar
        {
            Modifier = Modifier.FillMaxWidth().TestTag("native.dashboard.appbar"),
            // The language switch heads the board itself (StudyHeader), as on iOS.
            Title = Heading(Localize(NativeStudyStart.PageTitleKey(Dashboard)), palette, 20,
                Modifier.Semantics(semantics => semantics.Heading())),
            Actions = actions,
        };
    }

    private ComposableNode HeaderIconButton(string label, string tag, Action command, Icon icon,
        AndroidVisualPalette palette)
    {
        var button = new IconButton(command, enabled: !Busy.Value)
        {
            Modifier = Modifier.TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        icon.Tint = palette.Text;
        button.Add(icon);
        return button;
    }
}
