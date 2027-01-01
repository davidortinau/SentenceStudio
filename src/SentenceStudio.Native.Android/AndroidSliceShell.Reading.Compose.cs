using System.Globalization;
using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Compose Reading (iOS ReadingComponent): the title and the text in one lazy list, a script as
/// sections and speakers' lines and prose as paragraphs, a player that floats over the bottom of
/// the text and folds to its play button while the learner scrolls on, and the word panel beside
/// the text from 700 dp (a phone also needs 500 dp of height) or as a standard bottom sheet
/// otherwise. The top app bar holds the
/// translations toggle and the text size; the shell puts Sam's entry with them.
/// AndroidSliceShell.Reading.Passage.Compose.cs draws the blocks, .Player the player and
/// .WordPanel the panel; AndroidReadingLayout holds the decisions that need no platform.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeReadingPresenter? _reading;
    private bool _readingSpeedMenuOpen;
    private bool _readingModeMenuOpen;
    // The learner is scrolling on through the text: the player is only its play button.
    private bool _readingPlayerCollapsed;
    // The screen is scrolling to the line being played; that scroll does not fold the player.
    private volatile bool _readingFollowing;

    internal NativeReadingState Reading { get; private set; } = new(NativePhase.Loading);

    private async Task OpenReadingAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeReadingPresenter>();
        presenter.StateChanged += OnReadingChanged;
        _reading = presenter;
        Publish(() => Reading = new(NativePhase.Loading));
        var state = await presenter.OpenAsync(launch, cancellationToken);
        Publish(() =>
        {
            if (ReferenceEquals(_reading, presenter))
                Reading = state;
        });
    }

    private async Task ExitReadingAsync(CancellationToken cancellationToken)
    {
        if (_reading is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseReading()
    {
        if (_reading is { } presenter)
        {
            presenter.StateChanged -= OnReadingChanged;
            presenter.Dispose();
        }
        _reading = null;
        _readingSpeedMenuOpen = false;
        _readingModeMenuOpen = false;
        _readingPlayerCollapsed = false;
        _readingFollowing = false;
    }

    private void OnReadingChanged(NativeReadingState state)
    {
        Publish(() => Reading = state);
    }

    /// <summary>Reading commands bypass the shell's busy gate so a word lookup does not disable Back; the presenter serializes them.</summary>
    private void ReadingCommand(Func<NativeReadingPresenter, CancellationToken, Task<NativeReadingState>> command)
    {
        if (_reading is not { } presenter)
            return;
        _ = RunReadingAsync(presenter, command);
    }

    private async Task RunReadingAsync(NativeReadingPresenter presenter,
        Func<NativeReadingPresenter, CancellationToken, Task<NativeReadingState>> command)
    {
        try
        {
            var state = await command(presenter, _lifetime.Token);
            Publish(() =>
            {
                if (ReferenceEquals(_reading, presenter))
                    Reading = state;
            });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    private ComposableNode RenderReading(AndroidVisualPalette palette)
    {
        var state = Reading;
        var ready = state.Phase == NativePhase.Ready;
        var header = ScreenHeader(Localize(NativeReadingText.Title), palette,
            back: true, backAutomationId: NativeReadingAccess.Back);
        if (ready && header is TopAppBar bar)
            bar.Actions = ReadingToolbar(state, palette);
        var page = new Column
        {
            Modifier.FillMaxSize().Background(palette.Background).TestTag("native.reading.page"),
        };
        // Split at a partly folded hinge, the bar heads the text's pane (ReadingFoldPanes).
        if (ready && ReadingFoldSplit() is not null)
        {
            page.Add(ReadingReader(state, palette, header));
            return page;
        }
        page.Add(header);
        page.Add(ready ? ReadingReader(state, palette) : ReadingStatus(state, palette));
        return page;
    }

    /// <summary>Loading, and the states that offer only Go Back.</summary>
    private ComposableNode ReadingStatus(NativeReadingState state, AndroidVisualPalette palette)
    {
        var viewport = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().Weight(1f)
                .VerticalScroll(_quizScroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 16)
                .TestTag(NativeReadingAccess.Screen),
        };
        if (state.Phase is NativePhase.Idle or NativePhase.Loading)
        {
            const string wait = NativeReadingAccess.Loading;
            // The text's column, without the word panel's place beside it.
            var beside = AndroidReadingLayout.IsSideBySide(WindowWidthDp, WindowHeightDp, SmallestWidthDp) ? AndroidReadingLayout.PanelWidthDp(WindowWidthDp) : 0;
            var text = new Column(Arrangement.SpacedBy(12))
            {
                Modifier.WidthIn(max: Math.Min(AndroidReadingLayout.TextMaxWidthDp, WindowWidthDp - beside) - 2 * AndroidVisualTheme.PagePadding).FillMaxWidth(),
                WaitSaid(wait, Localize(NativeReadingText.LoadingPassage), palette),
                WaitBar(wait + ".title", 0.6f, ActivityDp(32), palette),
            };
            foreach (var line in WaitLines(wait + ".line", 9, ActivityDp(22), palette))
                text.Add(line);
            viewport.Add(text);
            return viewport;
        }
        var empty = state.Phase == NativePhase.Empty;
        viewport.Add(StatusAlert(
            Localize(state.ErrorKey ?? NativeReadingText.NoContent), palette,
            error: !empty,
            automationId: empty ? NativeReadingAccess.Empty : NativeReadingAccess.Error));
        viewport.Add(Action(Localize(NativeReadingText.GoBack),
            NativeReadingAccess.GoBack, ExitActivity, !Busy.Value, primary: false));
        return viewport;
    }

    /// <summary>
    /// Every line's translation, and smaller or larger text. The translations toggle shows the
    /// language code, outlined while off and filled while on.
    /// </summary>
    private ComposableNode ReadingToolbar(NativeReadingState state, AndroidVisualPalette palette)
    {
        var translationsLabel = Localize(NativeReadingText.Translations);
        var shown = state.AllTranslationsShown;
        var translations = new OutlinedIconToggleButton(shown,
            _ => ReadingCommand((presenter, token) => presenter.ToggleAllTranslationsAsync(token)))
        {
            Modifier = Modifier.TestTag(NativeReadingAccess.Translations)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription($"{translationsLabel}, {state.TranslationLanguageCode}");
                    semantics.Selected(shown);
                }),
            Shape = Shape.RoundedCorners(8),
        };
        translations.Add(new Text(state.TranslationLanguageCode)
        {
            FontSize = new Sp(13),
            FontWeight = FontWeight.Bold,
            MaxLines = 1,
        });
        return new Row(Arrangement.SpacedBy(0), Alignment.Vertical.CenterVertically)
        {
            translations,
            ReadingIconButton(NativeReadingAccess.FontSmaller, Localize(NativeReadingText.TextSmaller),
                new Icon(Resource.Drawable.ic_text_decrease, null),
                () => ReadingCommand((presenter, token) => presenter.StepFontSizeAsync(-1, token)),
                state.CanStepFontDown, palette.Text, palette),
            ReadingIconButton(NativeReadingAccess.FontLarger, Localize(NativeReadingText.TextLarger),
                new Icon(Resource.Drawable.ic_text_increase, null),
                () => ReadingCommand((presenter, token) => presenter.StepFontSizeAsync(1, token)),
                state.CanStepFontUp, palette.Text, palette),
        };
    }

    private static ComposableNode ReadingIconButton(string tag, string label, Icon icon, Action action,
        bool enabled, Color tint, AndroidVisualPalette palette, int size = 24)
    {
        var button = new IconButton(action, enabled: enabled)
        {
            Modifier = Modifier.TestTag(tag).Semantics(semantics => semantics.ContentDescription(label)),
        };
        icon.Modifier = Modifier.Size(size);
        icon.Tint = enabled ? tint : palette.SecondaryText.WithOpacity(0.5f);
        button.Add(icon);
        return button;
    }

    /// <summary>
    /// The text, the player over it and, side by side or as a bottom sheet, the word panel. Its
    /// own composition holds the list's scroll state, follows the audio and folds the player.
    /// </summary>
    /// <summary>Where Reading splits at a partly folded hinge, from the content's top; null when it does not.</summary>
    private NativeFoldSplit? ReadingFoldSplit() =>
        NativeAdaptiveLayout.ReadingSplitsAtHinge(WindowPosture) ? ContentFoldSplit() : null;

    /// <param name="header">The app bar, given only when the page splits at a hinge: it heads the text's pane.</param>
    private ComposableNode ReadingReader(NativeReadingState state, AndroidVisualPalette palette,
        ComposableNode? header = null) =>
        new Composed(composer =>
        {
            var list = composer.RememberLazyListState();
            var sideScroll = composer.Remember(() => new ComposeScrollState());
            var sheetScroll = composer.Remember(() => new ComposeScrollState());
            var width = WindowWidthDp;
            // A partly folded foldable: the text on one side of the hinge, the panel on the other.
            var fold = header is null ? null : ReadingFoldSplit();
            var wide = fold is not null || AndroidReadingLayout.IsSideBySide(width, WindowHeightDp, SmallestWidthDp);
            var notice = MessageBanners(state.Notice, palette, NativeReadingAccess.Notice);
            var rows = AndroidReadingLayout.Rows(state, notice is not null);
            var density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
            var lineOffset = -(int)(WindowHeightDp * AndroidReadingLayout.FollowedLineShare * density);

            // The current line scrolls into view when it changes, and stays put otherwise, so
            // closing the panel or a redraw does not pull the text back to it.
            var followRow = AndroidReadingLayout.FollowedRow(state, rows);
            composer.Effect((long)state.CurrentUnitIndex, cancellationToken =>
                FollowReadingRowAsync(list, followRow, lineOffset, cancellationToken));
            // Without the side panel the sheet covers the bottom of the screen: a chosen word comes up above it.
            var token = !wide && state.WordPanel is { TokenId: >= 0 } chosen ? chosen.TokenId : -1;
            var tokenRow = AndroidReadingLayout.RowOfToken(state, rows, token);
            composer.Effect(AndroidEffectKey.Of("native.reading.word", token), cancellationToken =>
                FollowReadingRowAsync(list, tokenRow, lineOffset, cancellationToken));

            var collapsed = AndroidReadingLayout.PlayerCollapsed(_readingPlayerCollapsed,
                list.IsScrollInProgress, _readingFollowing, list.LastScrolledForward, !list.CanScrollBackward);
            composer.SideEffect(() => _readingPlayerCollapsed = collapsed);

            var gutter = AndroidVisualTheme.PagePadding;
            var speakerWidth = AndroidReadingLayout.SpeakerColumnDp(state, WindowFontScale);
            var text = new LazyColumn<AndroidReadingLayout.Row>(rows,
                row => ReadingRow(row, state, notice, palette, wide, gutter, speakerWidth))
            {
                Key = row => row.Key,
                State = list,
                ContentPadding = new PaddingValues(bottom: AndroidReadingLayout.PlayerRoomDp),
                Modifier = Modifier.FillMaxHeight().WidthIn(max: AndroidReadingLayout.TextMaxWidthDp)
                    .FillMaxWidth().TestTag(NativeReadingAccess.Passage),
            };
            var column = new Box
            {
                fold is not null ? Modifier.FillMaxWidth().Weight(1f)
                    : wide ? Modifier.FillMaxHeight().Weight(1f) : Modifier.FillMaxWidth().Weight(1f),
                text,
                ReadingPlayer(state, palette, wide, collapsed, gutter),
            };
            if (fold is { } split)
            {
                // The bar and the text fill the first side of the hinge.
                var first = new Column
                {
                    split.Axis == NativeHingeOrientation.Vertical
                        ? Modifier.Width((int)Math.Round(split.FirstDp)).FillMaxHeight()
                        : Modifier.FillMaxWidth().Height((int)Math.Round(split.FirstDp)),
                    header!,
                    column,
                };
                return ReadingFoldPanes(split, first, state, palette, sideScroll);
            }
            if (wide)
                return new Row
                {
                    Modifier.FillMaxWidth().Weight(1f).TestTag(NativeReadingAccess.Screen),
                    column,
                    ReadingSidePanel(state, palette, sideScroll, AndroidReadingLayout.PanelWidthDp(width)),
                };
            var page = new Column
            {
                Modifier.FillMaxWidth().Weight(1f).TestTag(NativeReadingAccess.Screen),
                column,
            };
            if (state.WordPanel is { } panel)
            {
                page.Add(ReadingWordSheet(panel, state, palette, sheetScroll));
                page.Add(new BackHandler(
                    () => ReadingCommand((presenter, cancel) => presenter.CloseWordPanelAsync(cancel)),
                    enabled: true));
            }
            return page;
        });

    /// <summary>
    /// The text on the first side of a partly folded hinge and the word panel on the other:
    /// beside it held as a book, under it on a tabletop. Nothing is drawn across the fold.
    /// </summary>
    private ComposableNode ReadingFoldPanes(NativeFoldSplit split, ComposableNode text,
        NativeReadingState state, AndroidVisualPalette palette, ComposeScrollState panelScroll)
    {
        var gap = (int)Math.Round(split.GapDp);
        if (split.Axis == NativeHingeOrientation.Vertical)
            return new Row
            {
                Modifier.FillMaxSize().TestTag(NativeReadingAccess.Screen),
                text,
                gap >= 1 ? new Spacer(Modifier.Width(gap).FillMaxHeight())
                    : new VerticalDivider { Color = palette.Border },
                ReadingSidePanel(state, palette, panelScroll, 0,
                    Modifier.Weight(1f).FillMaxHeight().Padding(start: AndroidVisualTheme.PagePadding)),
            };
        return new Column
        {
            Modifier.FillMaxSize().TestTag(NativeReadingAccess.Screen),
            text,
            gap >= 1 ? new Spacer(Modifier.Height(gap).FillMaxWidth())
                : new HorizontalDivider { Color = palette.Border },
            ReadingSidePanel(state, palette, panelScroll, 0,
                Modifier.Weight(1f).FillMaxWidth().Padding(start: AndroidVisualTheme.PagePadding)),
        };
    }

    private async Task FollowReadingRowAsync(LazyListState list, int row, int offset,
        CancellationToken cancellationToken)
    {
        if (row < 0)
            return;
        _readingFollowing = true;
        try
        {
            await list.AnimateScrollToItemAsync(row, offset, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _readingFollowing = false;
        }
    }

    private ComposableNode ReadingRow(AndroidReadingLayout.Row row, NativeReadingState state,
        ComposableNode? notice, AndroidVisualPalette palette, bool wide, int gutter, int speakerWidth) =>
        row.Kind switch
        {
            AndroidReadingLayout.RowKind.Header => ReadingHeader(state, palette, wide, gutter),
            AndroidReadingLayout.RowKind.Notice => new Box
            {
                Modifier.FillMaxWidth().Padding(start: gutter, end: gutter, bottom: 8),
                notice ?? new Box(),
            },
            _ => ReadingBlock(state.Blocks[row.Block], state, palette, gutter, speakerWidth),
        };

    // The title with what the text is: its kind, its length and how many of the learner's
    // words it has. It is the first thing in the list, so it scrolls away with the text.
    private ComposableNode ReadingHeader(NativeReadingState state, AndroidVisualPalette palette,
        bool wide, int gutter)
    {
        var title = Heading(state.ResourceTitle ?? Localize(NativeReadingText.Title), palette, 22,
            Modifier.TestTag(NativeReadingAccess.Title).Semantics(semantics => semantics.Heading()));
        title.MaxLines = 2;
        title.Overflow = TextOverflow.Ellipsis;
        var subtitle = Body(AndroidReadingLayout.Subtitle(state, wide, Localize), palette, secondary: true,
            Modifier.TestTag(NativeReadingAccess.Subtitle));
        subtitle.FontSize = new Sp(AndroidVisualTheme.CaptionSize);
        subtitle.MaxLines = 3;
        return new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().Padding(start: gutter + ReadingInset, end: gutter + ReadingInset,
                top: 8, bottom: 8),
            title,
            subtitle,
        };
    }
}
