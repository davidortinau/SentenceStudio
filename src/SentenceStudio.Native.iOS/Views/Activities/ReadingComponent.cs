using SentenceStudio.Shared.Reading;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The Reading page. The header, the passage and the player share one column; the word panel is
/// a second column at regular width and a sheet sized to its content at compact width.
/// ReadingComponent.Passage.cs draws the blocks, ReadingComponent.WordPanel.cs the panel.
/// </summary>
internal sealed partial class ReadingComponent : Component, IActivityPage
{
    /// <summary>Above this many tokens the blocks are drawn as they scroll in.</summary>
    private const int LazyTokenCount = 1500;
    private const double TouchTarget = LayoutMetrics.MinimumTouchHeight;
    /// <summary>A system bordered button pads its label 7 points above and below.</summary>
    private const double BorderedLabelHeight = TouchTarget - 14;
    /// <summary>And 12 points on each side (measured: an 11.5-point symbol gave a 35.5-point button).</summary>
    private const double BorderedLabelWidth = TouchTarget - 24;
    /// <summary>The longest comfortable line of the text column.</summary>
    private const double ColumnMaxWidth = 760;
    private const double PanelWidth = 300;
    // The window from which the panel is beside the text. An opened foldable iPhone on its side
    // is 951 by 669; upright it is 669 wide and reads full page with the sheet. A phone with no
    // open hinge is at most 440 tall on its side, and a split arrangement shows only its primary
    // part there, so it keeps the sheet too.
    private const double SideBySideMinWidth = 700;
    private const double SideBySidePhoneMinHeight = 500;
    // The text's share of a side-by-side arrangement: the least, the preferred and the greatest.
    private const double TextMinShare = 0.5;
    private const double TextShare = 0.6;
    private const double TextMaxShare = 0.7;

    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeReadingPresenter _presenter;
    private NativeReadingState _state = new(NativePhase.Loading);
    private long _toastClosedId;
    private double _sheetHeight;
    private double _playerHeight;
    // The person is scrolling on through the text: the player is only its play button.
    private bool _playerCollapsed;
    private double _columnHeight;
    private string _scrollTarget = string.Empty;
    private int _followedUnit = -1;
    private int _followedToken = -1;

    internal ReadingComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeReadingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeReadingText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private static string Count(int count, string oneKey, string manyKey) => count == 1
        ? Text(oneKey) : string.Format(CultureInfo.CurrentCulture, Text(manyKey), count);

    private void OnStateChanged(NativeReadingState state)
    {
        _state = state;
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: a word lookup must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeReadingState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeReadingState>> action)
    {
        try
        {
            _state = await action(_host.Lifetime);
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Reading action failed.");
            _state = _state with { Notice = NativeMessage.Error(NativeText.UnexpectedError) };
        }
        _host.Publish();
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var ready = state.Phase == NativePhase.Ready;
        // The window's own width, not the size class: no split view is on screen here to report
        // one, and the width follows a fold, a rotation and a resized iPad window.
        var regular = style.ViewportWidth >= SideBySideMinWidth
            && (!NativeDeviceIdiom.IsPhone || style.ViewportHeight >= SideBySidePhoneMinHeight);
        var page = ready ? WithToolbar(Reader(state, style, regular), state) : Status(state, style);
        var toast = NativeMessages.LatestToast(state.Notice) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return new Sheet("native.reading.sheet")
        {
            Destination = ready && !regular && state.WordPanel is { } panel ? WordSheet(panel, state, style) : null,
            // The sheet is as tall as its content, measured once it is drawn.
            Detents = FormattableString.Invariant($"height:{(_sheetHeight > 0 ? _sheetHeight : 280)}"),
            DragIndicator = "visible",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason) && _state.WordPanel is not null)
                    Fire(_presenter.CloseWordPanelAsync);
            },
            Children = [style.MessageToast("native.reading.toast", toast, id =>
            {
                if (id <= _toastClosedId)
                    return;
                _toastClosedId = id;
                _host.Publish();
            }, page)],
        };
    }

    /// <summary>Loading, and the states that offer only Go Back.</summary>
    private Element Status(NativeReadingState state, AppStyle style)
    {
        var items = new List<Element>();
        if (state.Phase is NativePhase.Idle or NativePhase.Loading)
        {
            var wide = Math.Min(style.ViewportWidth - 2 * LayoutMetrics.PhoneGutter, 560);
            items.Add(_wait.Said(NativeReadingAccess.Loading, Text(NativeReadingText.LoadingPassage), style));
            items.Add(_wait.Bar(NativeReadingAccess.Loading + ".title", 0.6, 32 * style.TextScale, wide));
            items.AddRange(_wait.Lines(NativeReadingAccess.Loading + ".line", 9, 22 * style.TextScale, wide));
        }
        else
        {
            var empty = state.Phase == NativePhase.Empty;
            if (!empty)
                items.Add(AppStyle.Glyph("native.reading.warning", "exclamationmark.triangle", AppColors.Warning,
                    imageScale: AppStyle.SourceImageScale));
            items.Add(style.Text(empty ? NativeReadingAccess.Empty : NativeReadingAccess.Error,
                Text(state.ErrorKey ?? NativeReadingText.NoContent), TextRole.Body1, AppTextTone.Secondary));
            items.Add(style.Button(NativeReadingAccess.GoBack, Text(NativeReadingText.GoBack), _host.Exit,
                AppButtonRole.Secondary));
        }
        return new Scroll(NativeReadingAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = Text(NativeReadingText.Title),
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [new Surface("native.reading.content")
            {
                Spacing = LayoutMetrics.PageGap,
                FlexibleWidth = true,
                PaddingTop = 16,
                PaddingLeading = LayoutMetrics.PhoneGutter,
                PaddingTrailing = LayoutMetrics.PhoneGutter,
                PaddingBottom = 16,
                Children = [.. items],
            }],
        };
    }

    private Element Reader(NativeReadingState state, AppStyle style, bool regular)
    {
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        var lazy = state.Sentences.Sum(sentence => sentence.Tokens.Length) > LazyTokenCount;
        var sheetShown = !regular && state.WordPanel is not null;
        Follow(state, sheetShown, lazy);
        // The title and the notices scroll away with the text; the text runs under the bar.
        var items = new List<Element> { Header(state, style, regular, gutter) };
        // Errors and warnings are banners under the title; success and info are the toast.
        if (ActivityParts.Banners("native.message.banner", NativeReadingAccess.Notice,
                NativeMessages.Banners(state.Notice), style) is { } banner)
            items.Add(banner.Padding(new EdgeInsets(0, gutter, 8, gutter)));
        items.AddRange(Blocks(state, style, gutter));
        // The player sits over the bottom of the text, which scrolls behind it; the text's
        // safe area ends at the player's top, so its last line can still be scrolled above it.
        var bottom = new List<Element>();
        // The sheet covers the bottom of the screen: the text's safe area ends at the sheet's top
        // edge while it is up, so a word scrolled to the middle is in view above it.
        if (sheetShown && _sheetHeight > _playerHeight)
        {
            // At most half the screen, so a tall sheet (large text) leaves some of the passage.
            var reserve = _sheetHeight - _playerHeight;
            if (_columnHeight > 0)
                reserve = Math.Min(reserve, _columnHeight / 2);
            bottom.Add(new Spacer("native.reading.sheet.reserve").Frame(height: reserve));
        }
        bottom.Add(Player(state, style, gutter, regular));
        Element primary = new Scroll(NativeReadingAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            // The text's own title is the first thing in the content, so it scrolls away.
            Title = string.Empty,
            Padding = 0,
            Spacing = 0,
            Lazy = lazy,
            ScrollTarget = _scrollTarget,
            ScrollAnchor = "center",
            ScrollAnimated = true,
            ContentIdentifier = NativeReadingAccess.Passage,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [.. items],
        }.OnScrollDirectionChange(towardEnd =>
        {
            if (towardEnd == _playerCollapsed)
                return;
            _playerCollapsed = towardEnd;
            _host.Publish();
        }).SafeAreaInset(VerticalEdge.Bottom, 0, [.. bottom]);
        // The header and the player have no fill of their own: the page colour is behind the whole
        // screen, under the bars and the safe areas too.
        var page = AppColors.Page.ToColor();
        if (!regular)
            return primary.OnGeometryChange(size => Measured(ref _columnHeight, size.Height)).Background(page);
        // An opened foldable iPhone on its side: the system places the text and the panel, the
        // text with the larger share.
        if (NativeDeviceIdiom.IsPhone)
            return new ArrangementView("native.reading.arrangement")
            {
                Style = "split",
                Children =
                [
                    primary.Background(page).SplitArrangementLayoutRatio(
                        minHorizontal: TextMinShare, idealHorizontal: TextShare, maxHorizontal: TextMaxShare),
                    SidePanel(state, style, gutter, leading: gutter).Background(page),
                ],
            }.Background(page);
        // An iPad has no hinge, and the system would stack the two when it is upright.
        return new HStack("native.reading.arrangement")
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 0,
            Children =
            [
                primary.Frame(maxWidth: ColumnMaxWidth),
                SidePanel(state, style, gutter, leading: 0).Frame(width: PanelWidth),
            ],
        }.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top)
            .Background(page);
    }

    /// <summary>
    /// Moves the scroll target when the current unit changes, and at compact width when a word is
    /// chosen. It stays put otherwise, so closing the panel or a redraw does not pull the text
    /// back to the line being played.
    /// </summary>
    private void Follow(NativeReadingState state, bool sheetShown, bool lazy)
    {
        if (state.CurrentUnitIndex != _followedUnit)
        {
            _followedUnit = state.CurrentUnitIndex;
            if (UnitAnchor(state, lazy) is { } anchor)
                _scrollTarget = anchor;
        }
        var token = sheetShown ? state.WordPanel!.TokenId : -1;
        if (token == _followedToken)
            return;
        _followedToken = token;
        if (token >= 0)
            _scrollTarget = $"{NativeReadingAccess.Word}.{token}";
    }

    /// <summary>
    /// A speaker's line is scrolled to as a whole. A sentence is scrolled to by its first word,
    /// except the first of a paragraph drawn lazily: the paragraph may not be drawn yet, and only
    /// the paragraph itself can then be found.
    /// </summary>
    private static string? UnitAnchor(NativeReadingState state, bool lazy)
    {
        var unit = state.CurrentUnitIndex;
        if (unit < 0 || state.Blocks.IsDefaultOrEmpty)
            return null;
        foreach (var block in state.Blocks)
        {
            if (unit < block.FirstUnit || unit >= block.FirstUnit + block.UnitCount)
                continue;
            return block.Kind == ReadingBlockKind.Dialogue || (lazy && unit == block.FirstUnit)
                ? block.AccessibilityId
                : state.CurrentUnitAnchorId ?? block.AccessibilityId;
        }
        return null;
    }

    // The title with what the text is: its kind, its length and how many of the learner's words
    // it has. It is the first thing in the scrolled content.
    private Element Header(NativeReadingState state, AppStyle style, bool regular, double gutter)
    {
        var title = style.Text(NativeReadingAccess.Title, state.ResourceTitle ?? Text(NativeReadingText.Title),
            TextRole.Title2, heading: true, lineLimit: 2);
        var subtitle = style.Text(NativeReadingAccess.Subtitle, Subtitle(state, regular), TextRole.Caption1,
            AppTextTone.Secondary, lineLimit: 3);
        return new VStack("native.reading.header")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Children = [title, subtitle],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
            .Padding(new EdgeInsets(8, gutter + InsetInBlock, 8, gutter + InsetInBlock));
    }

    // Show or hide every line's translation, and smaller or larger text, in the bar; Sam's
    // entry follows them.
    private Element WithToolbar(Element page, NativeReadingState state)
    {
        var shown = state.AllTranslationsShown;
        return new Toolbar("native.reading.toolbar")
        {
            Children =
            [
                page,
                BarItem(new ActionButton(NativeReadingAccess.Translations)
                {
                    // The code drawn as an image: the toolbar rail of an opened foldable iPhone on
                    // its side holds only plain bar buttons with an image, and a custom label
                    // or a prominent style makes a button of its own in a bar across the top.
                    // On, the code is cut out of a filled box; the accessibility text names it.
                    // A new key for each state: the bar keeps the image it first drew for a label.
                    Children = [new Label(NativeReadingAccess.Translations + (shown ? ".label.on" : ".label"))
                    {
                        Title = state.TranslationLanguageCode,
                        Children = [new TextImage(NativeReadingAccess.Translations + (shown ? ".code.on" : ".code"))
                        {
                            Text = state.TranslationLanguageCode,
                            Filled = shown,
                        }],
                    }],
                    AccessibilityText = Text(NativeReadingText.Translations),
                    AccessibilitySelected = shown,
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    Action = () => Fire(_presenter.ToggleAllTranslationsAsync),
                }),
                BarItem(SizeButton(NativeReadingAccess.FontSmaller, "textformat.size.smaller",
                    NativeReadingText.TextSmaller, -1, state.CanStepFontDown)),
                BarItem(SizeButton(NativeReadingAccess.FontLarger, "textformat.size.larger",
                    NativeReadingText.TextLarger, 1, state.CanStepFontUp)),
            ],
        };
    }

    private static ToolbarItem BarItem(ActionButton button) => new(button.Key + ".item")
    {
        Placement = "primaryAction",
        Children = [button],
    };

    private ActionButton SizeButton(string id, string symbol, string labelKey, int direction, bool enabled) =>
        new(id)
        {
            Title = Text(labelKey),
            Symbol = symbol,
            IsEnabled = enabled,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Action = () => Fire(token => _presenter.StepFontSizeAsync(direction, token)),
        };

    private static string Subtitle(NativeReadingState state, bool regular)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(state.ResourceKind))
            parts.Add(state.ResourceKind);
        if (regular && state.SectionCount > 0)
            parts.Add(Count(state.SectionCount, NativeReadingText.SceneCountOne, NativeReadingText.SceneCount));
        parts.Add(state.HasDialogue
            ? Count(state.UnitCount, NativeReadingText.LineCountOne, NativeReadingText.LineCount)
            : Count(state.SentenceCount, NativeReadingText.SentenceCountOne, NativeReadingText.SentenceCount));
        if (state.VocabularyWordCount > 0)
            parts.Add(Count(state.VocabularyWordCount, NativeReadingText.YourWordCountOne,
                NativeReadingText.YourWordCount));
        return string.Join(" · ", parts);
    }

    // One bar under the text: previous line, play or pause, next line, the position as a count
    // and a track, the mode and the speed. While the audio is prepared the count and track give
    // way to a message, so nothing above the bar moves when the audio is ready.
    private Element Player(NativeReadingState state, AppStyle style, double gutter, bool regular)
    {
        var play = Text(state.IsPlaying ? NativeReadingText.Pause : NativeReadingText.Play);
        Element playButton = new ActionButton(NativeReadingAccess.PlayPause)
        {
            Style = "borderedProminent",
            IsEnabled = state.IsAudioLoaded,
            AccessibilityText = play,
            MinHeight = BorderedLabelHeight,
            TintLight = AppColors.Primary.Light,
            TintDark = AppColors.Primary.Dark,
            Action = () => Fire(_presenter.TogglePlaybackAsync),
            // The system capsule around a label this wide is a 44-point circle.
            Children = [((Element)new AppSymbol(NativeReadingAccess.PlayPause + ".symbol")
            {
                Name = state.IsPlaying ? "pause.fill" : "play.fill",
                ColorLight = AppColors.OnPrimary.Light,
                ColorDark = AppColors.OnPrimary.Dark,
                AccessibilityHidden = true,
            }).Frame(minWidth: BorderedLabelWidth)],
        };
        if (_playerCollapsed)
            return ControlSized(new Surface(NativeReadingAccess.Player)
            {
                Axis = "horizontal",
                PaddingTop = 6,
                PaddingBottom = 6,
                PaddingLeading = 6,
                PaddingTrailing = 6,
                CornerRadius = 28,
                FillLight = AppColors.Card.Light,
                FillDark = AppColors.Card.Dark,
                Children = [playButton],
            }, style).Padding(new EdgeInsets(4, gutter, 0, gutter))
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .OnGeometryChange(size => Measured(ref _playerHeight, size.Height));
        var row = new List<Element>
        {
            IconButton(NativeReadingAccess.Previous, "backward.end.fill", Text(NativeReadingText.PreviousLine),
                () => Fire(_presenter.PreviousSentenceAsync), state.CanNavigate),
            playButton,
            IconButton(NativeReadingAccess.Next, "forward.end.fill", Text(NativeReadingText.NextLine),
                () => Fire(_presenter.NextSentenceAsync), state.CanNavigate),
        };
        row.AddRange(Position(state, ControlStyle(style)));
        row.Add(MenuPicker(NativeReadingAccess.Mode, Text(NativeReadingText.PlaybackMode),
            [
                new PickerOption { Value = nameof(NativeReadingPlaybackMode.Continuous),
                    Title = Text(NativeReadingText.ModeContinuous) },
                new PickerOption { Value = nameof(NativeReadingPlaybackMode.LineByLine),
                    Title = Text(NativeReadingText.ModeLineByLine) },
            ],
            state.PlaybackMode.ToString(),
            value =>
            {
                if (Enum.TryParse<NativeReadingPlaybackMode>(value, out var mode) && mode != _state.PlaybackMode)
                    Fire(token => _presenter.SetPlaybackModeAsync(mode, token));
            }, compact: !regular, pill: true));
        row.Add(MenuPicker(NativeReadingAccess.Speed, Text(NativeReadingText.PlaybackSpeed),
            [.. NativeReadingPresenter.PlaybackSpeeds.Select(speed => new PickerOption
            {
                Value = SpeedValue(speed),
                Title = speed.ToString("0.0#", CultureInfo.CurrentCulture) + "×",
            })],
            SpeedValue(NativeReadingPresenter.PlaybackSpeeds.Contains(state.PlaybackSpeed) ? state.PlaybackSpeed : 1.0f),
            value =>
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)
                    && speed != _state.PlaybackSpeed)
                    Fire(token => _presenter.SetPlaybackSpeedAsync(speed, token));
            }, compact: !regular));
        Element bar = new Surface(NativeReadingAccess.Player)
        {
            Axis = "horizontal",
            // On a narrow display the 44-point controls sit edge to edge, which leaves the track some room.
            Spacing = regular ? 4 : 0,
            FlexibleWidth = true,
            PaddingTop = 6,
            PaddingBottom = 6,
            PaddingLeading = regular ? 8 : 6,
            PaddingTrailing = regular ? 8 : 6,
            CornerRadius = 28,
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children = [.. row],
        };
        // Close to the bottom edge: the text above it scrolls behind it.
        return ControlSized(bar, style).Padding(new EdgeInsets(4, gutter, 0, gutter))
            .OnGeometryChange(size => Measured(ref _playerHeight, size.Height));
    }

    private IEnumerable<Element> Position(NativeReadingState state, AppStyle style)
    {
        if (state.IsAudioLoaded)
        {
            var spoken = state.PositionUnitIndex >= 0
                ? string.Format(CultureInfo.CurrentCulture, Text(NativeReadingText.UnitPosition),
                    state.PositionUnitIndex + 1, state.UnitCount)
                : state.UnitCounter;
            yield return ((Element)style.Text(NativeReadingAccess.UnitCounter, state.UnitCounter, TextRole.Caption1,
                AppTextTone.Secondary, lineLimit: 1, accessibilityText: spoken))
                .FixedSize().Padding(new EdgeInsets(0, 4, 0, 4));
            yield return ((Element)AppStyle.Bar(NativeReadingAccess.Progress, Math.Max(state.PositionUnitIndex + 1, 0),
                Math.Max(state.UnitCount, 1), 4, completion: true, spoken))
                .Frame(minWidth: 16, maxWidth: double.PositiveInfinity);
            yield break;
        }
        // Preparing, or the reason there is no audio; Play is off in both.
        var message = state.IsGeneratingAudio ? Text(NativeReadingText.AudioPreparing)
            : state.AudioStatusKey is { } key
                ? state.AudioStatusDetail is { } detail
                    ? string.Format(CultureInfo.CurrentCulture, Text(key), detail) : Text(key)
                : string.Empty;
        yield return ((Element)style.Text(
                state.IsGeneratingAudio ? NativeReadingAccess.AudioPreparing : NativeReadingAccess.AudioStatus,
                message, TextRole.Caption1, AppTextTone.Secondary, lineLimit: 3))
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
            .Padding(new EdgeInsets(0, 4, 0, 4));
    }

    private static Element MenuPicker(string id, string title, PickerOption[] options, string selection,
        Action<string> changed, bool compact, bool pill = false)
    {
        var chosen = options.FirstOrDefault(option => option.Value == selection)?.Title ?? string.Empty;
        Element label = new StyledText(id + ".value")
        {
            Value = chosen,
            Size = compact ? 13 : 15,
            Weight = 600,
            LineLimit = 1,
            ColorLight = AppColors.Text.Light,
            ColorDark = AppColors.Text.Dark,
        };
        label = pill
            ? label.Padding(new EdgeInsets(6, compact ? 8 : 10, 6, compact ? 8 : 10))
                .Background(Shape.Capsule.Fill(AppColors.Page.ToColor()))
            : label.Padding(new EdgeInsets(0, 6, 0, 6));
        // A system menu holding an inline picker: the label can then be a full 44 points tall,
        // which the menu picker's own label is not.
        return new Menu(id)
        {
            Title = title,
            AccessibilityText = $"{title}, {chosen}",
            Label = [label.Frame(minWidth: TouchTarget, minHeight: TouchTarget).ContentShape(Shape.Rectangle)],
            Children =
            [
                new Picker(id + ".options")
                {
                    Style = "inline",
                    Title = title,
                    Options = options,
                    Selection = selection,
                    Changed = changed,
                },
            ],
        }.FixedSize();
    }

    /// <summary>The index of the largest text size that is not an accessibility size ("xxxLarge").</summary>
    private const int LargestStandardTextSize = 6;

    /// <summary>
    /// The style for the controls around the text. They stop growing at the largest standard
    /// text size: the bars cannot wrap, and the text itself has its own size control.
    /// </summary>
    private static AppStyle ControlStyle(AppStyle style) => style.DynamicType > LargestStandardTextSize
        ? new AppStyle(style.Appearance, style.ViewportWidth, LargestStandardTextSize, style.ViewportHeight) : style;

    /// <summary>The same limit for a system control, which follows the system text size by itself.</summary>
    private static Element ControlSized(Element element, AppStyle style) =>
        style.DynamicType > LargestStandardTextSize ? element.DynamicTypeSize(DynamicTypeSize.XxxLarge) : element;

    /// <summary>A plain symbol button whose whole 44-point square takes the tap.</summary>
    private static Element IconButton(string id, string symbol, string label, Action action, bool enabled = true,
        ColorPair? color = null, string imageScale = "") => new ActionButton(id)
    {
        Style = "plain",
        IsEnabled = enabled,
        AccessibilityText = label,
        Action = action,
        Children = [((Element)new AppSymbol(id + ".symbol")
        {
            Name = symbol,
            ColorLight = color?.Light ?? string.Empty,
            ColorDark = color?.Dark ?? string.Empty,
            ImageScale = imageScale,
            Opacity = enabled ? 1 : 0.4,
            AccessibilityHidden = true,
        }).Frame(minWidth: TouchTarget, minHeight: TouchTarget).ContentShape(Shape.Rectangle)],
    };

    private static string SpeedValue(float speed) => speed.ToString("0.0#", CultureInfo.InvariantCulture);

    /// <summary>Keeps a measured height and redraws when it changed by a point or more.</summary>
    private void Measured(ref double field, double value)
    {
        value = Math.Ceiling(value);
        if (Math.Abs(value - field) < 1)
            return;
        field = value;
        _host.Publish();
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
