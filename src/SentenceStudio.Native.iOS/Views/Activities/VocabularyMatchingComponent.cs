using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Vocabulary Matching page (source VocabularyMatchingScreen and VocabularyMatchingCompleteView):
// the matched and missed counts over the tile grid, New game in the navigation bar and the
// Show all / Hide native toggle in the "More" menu.
internal sealed class VocabularyMatchingComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeMatchingPresenter _presenter;
    private NativeMatchingState _state = new(NativePhase.Loading);

    internal VocabularyMatchingComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeMatchingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeMatchingText.Title;

    public bool IsEmpty => _state.Phase == NativePhase.Empty;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeMatchingState state)
    {
        _state = state;
        _host.Publish();
    }

    // Tile taps do not take the controller's busy gate: the presenter serializes them and the
    // 600 ms check must not disable navigation (source VocabularyMatchingScreen.Fire).
    private void Fire(Func<CancellationToken, Task<NativeMatchingState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeMatchingState>> action)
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
            _host.Logger?.LogError(ex, "Next Vocabulary Matching action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
        }
        _host.Publish();
    }

    /// <summary>Source CSS: 2 columns up to 768 pt wide, 4 columns above.</summary>
    internal static int Columns(double viewportWidth) => viewportWidth <= 768 ? 2 : 4;

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        var centered = false;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.Add(_wait.Said(NativeMatchingAccess.Loading, Text(NativeMatchingText.Loading), style));
                var columns = Columns(style.ViewportWidth);
                items.AddRange(Enumerable.Range(0, 16 / columns).Select(row =>
                    _wait.Row($"{NativeMatchingAccess.Loading}.row.{row}", columns, 64, ActivityWait.PageWidth(style), style.Appearance.BootstrapRadius, 8)));
                break;
            case NativePhase.Summary:
                items.Add(Complete(state, style));
                break;
            case NativePhase.Ready:
                if (state.ErrorKey is { } error)
                    items.Add(style.InlineMessage(NativeMatchingAccess.Error, Text(error), NativeMessageKind.Error,
                        Text, compact: true));
                items.Add(Status(state, style));
                items.Add(Grid(state, style));
                break;
            default:
                // Empty, Blocked and Error offer only Go Back (source empty state).
                centered = true;
                items.Add(style.Text(state.Phase == NativePhase.Empty
                        ? NativeMatchingAccess.Empty : NativeMatchingAccess.Error,
                    Text(state.ErrorKey ?? NativeMatchingText.NoVocabulary), TextRole.Body1,
                    AppTextTone.Secondary));
                items.Add(style.Button(NativeMatchingAccess.EmptyBack, Text(NativeMatchingText.GoBack), _host.Exit,
                    AppButtonRole.Secondary));
                break;
        }
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        // Source: the playing board is a bounded stack, not a Scroll, so the tile rows share the
        // height below the status row (Features/Activities/VocabularyMatchingScreen.cs:111-119).
        // A titled Surface (.16) is that page; the other phases scroll.
        Element page = state.Phase == NativePhase.Ready
            ? new Surface(NativeMatchingAccess.Screen)
            {
                Title = Text(NativeMatchingText.Title),
                TitleDisplayMode = "inline",
                FillLight = AppColors.Page.Light,
                FillDark = AppColors.Page.Dark,
                FlexibleWidth = true,
                FlexibleHeight = true,
                Children = [Content(items, centered, gutter, flexibleHeight: true)],
            }
            : new Scroll(NativeMatchingAccess.Screen)
            {
                TitleDisplayMode = "inline",
                TabBarHidden = true,
                Title = Text(NativeMatchingText.Title),
                Padding = 0,
                BackgroundLight = AppColors.Page.Light,
                BackgroundDark = AppColors.Page.Dark,
                Children = [Content(items, centered, gutter, flexibleHeight: false)],
            };
        // Source WithTabBarHidden on the board, as the Scroll phases do. iOS only: the runtime maps
        // the tabBar placement to .automatic on macOS, which hides the whole window toolbar
        // (Back, New Game, More) and traps the learner (macOS Area G-1).
        if (state.Phase == NativePhase.Ready && OperatingSystem.IsIOS())
            page = page.ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.TabBar);
        // The root stays the same Toolbar on every path; Blocked has no toolbar actions.
        var toolbar = new List<Element> { page };
        if (state.Phase != NativePhase.Blocked)
        {
            toolbar.Add(new ToolbarItem(NativeMatchingAccess.NewGame + ".item")
            {
                Placement = "primaryAction",
                Children =
                [
                    new ActionButton(NativeMatchingAccess.NewGame)
                    {
                        Title = Text(NativeMatchingText.NewGame),
                        Symbol = "arrow.clockwise",
                        AccessibilityText = Text(NativeMatchingText.NewGame),
                        Action = () => Fire(_presenter.RestartAsync),
                    },
                ],
            });
            // Titled, so a toolbar out of room lists it in its own "More" menu (issue #218).
            toolbar.Add(new ToolbarItem(NativeMatchingAccess.Menu + ".item")
            {
                Placement = "primaryAction",
                Children =
                [
                    new Menu(NativeMatchingAccess.Menu)
                    {
                        Title = Text("More"),
                        Symbol = "ellipsis.circle",
                        IconOnly = true,
                        Children =
                        [
                            new ActionButton(NativeMatchingAccess.HideToggle)
                            {
                                Title = Text(state.HideNativeWords
                                    ? NativeMatchingText.ShowAll : NativeMatchingText.HideNative),
                                Action = () => Fire(_presenter.ToggleHideNativeAsync),
                            },
                        ],
                    },
                ],
            });
        }
        return new Toolbar("native.matching.toolbar") { Children = [.. toolbar] };
    }

    private static Surface Content(List<Element> items, bool centered, double gutter, bool flexibleHeight) =>
        new("native.matching.content")
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            FlexibleHeight = flexibleHeight,
            FrameAlignment = centered ? "center" : "leading",
            Alignment = centered ? "center" : "leading",
            PaddingTop = 16,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            PaddingBottom = 16,
            Children = [.. items],
        };

    // Source Status: a green check with "matched/total" and a red cross with the misses, 20 apart.
    private static Surface Status(NativeMatchingState state, AppStyle style) => new(NativeMatchingAccess.Status)
    {
        Axis = "horizontal",
        Spacing = 20,
        Alignment = "center",
        Children =
        [
            new Surface(NativeMatchingAccess.MatchedCount)
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                AccessibilityText = string.Format(CultureInfo.CurrentCulture, "{0} {1}/{2}",
                    Text(NativeMatchingText.Matched), state.MatchedPairs, state.TotalPairs),
                Children =
                [
                    AppStyle.Glyph(NativeMatchingAccess.MatchedCount + ".icon", "checkmark.circle.fill",
                        AppColors.Success, imageScale: AppStyle.SourceImageScale),
                    style.Text(NativeMatchingAccess.MatchedCount + ".text",
                        $"{state.MatchedPairs}/{state.TotalPairs}", TextRole.Small),
                ],
            },
            new Surface(NativeMatchingAccess.MissCount)
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                AccessibilityText = string.Format(CultureInfo.CurrentCulture, "{0} {1}",
                    Text(NativeMatchingText.Misses), state.Misses),
                Children =
                [
                    AppStyle.Glyph(NativeMatchingAccess.MissCount + ".icon", "xmark.circle.fill",
                        AppColors.Wrong, imageScale: AppStyle.SourceImageScale),
                    style.Text(NativeMatchingAccess.MissCount + ".text",
                        state.Misses.ToString(CultureInfo.CurrentCulture), TextRole.Small),
                ],
            },
        ],
    };

    // Source Grid: rows of equal columns (2 on a phone, 4 from 768) that share the height below the
    // status row, a 4-point gap on a phone. Every tile, including a hidden native placeholder,
    // takes the same slot so the board keeps its shape. Above 768 the grid is at most 1100 wide
    // and centred (Features/Activities/VocabularyMatchingScreen.cs:173-199).
    private Surface Grid(NativeMatchingState state, AppStyle style)
    {
        var tiles = state.Tiles.IsDefault ? [] : state.Tiles;
        var columns = Columns(style.ViewportWidth);
        var gap = style.ViewportWidth <= 768 ? 4 : LayoutMetrics.ItemGap;
        var rows = new List<Element>();
        for (var start = 0; start < tiles.Length; start += columns)
        {
            var cells = new List<Element>();
            for (var index = start; index < start + columns; index++)
                cells.Add(index < tiles.Length
                    ? Tile(tiles[index], state, style)
                    : Placeholder($"{NativeMatchingAccess.Grid}.filler{index}"));
            rows.Add(new Surface($"{NativeMatchingAccess.Grid}.row{start / columns}")
            {
                Axis = "horizontal",
                Spacing = gap,
                FlexibleWidth = true,
                FlexibleHeight = true,
                Children = [.. cells],
            });
        }
        return new Surface(NativeMatchingAccess.Grid)
        {
            Spacing = gap,
            FlexibleWidth = true,
            FlexibleHeight = true,
            MaxWidth = style.ViewportWidth <= 768 ? 0 : WideGridMaxWidth,
            FrameAlignment = "center",
            Children = [.. rows],
        };
    }

    private const double WideGridMaxWidth = 1100;

    // Hidden native tile: an empty slot of a tile's size with no text or accessibility element.
    // An empty Surface has no accessibility element, as the source VStack. Do not set
    // AccessibilityHidden here: on runtime .17 it gave the tile beside it the full row width as
    // its accessibility frame, and a tap on that frame hit the other column (parity README,
    // "Matching accessibility").
    private static Surface Placeholder(string key) => new(key)
    {
        FlexibleWidth = true,
        FlexibleHeight = true,
        MinHeight = LayoutMetrics.MinimumTouchHeight,
    };

    private Element Tile(NativeMatchingTile tile, NativeMatchingState state, AppStyle style)
    {
        if (!tile.IsVisible && !tile.IsMatched)
            return Placeholder(tile.AccessibilityId);
        var appearance = style.Appearance;
        var foreground = tile.IsSelected ? appearance.OnPrimary
            : tile.IsMatched ? appearance.SecondaryText : appearance.Text;
        var fill = tile.IsSelected ? appearance.Primary : appearance.BodyBackground;
        var border = tile.IsSelected ? appearance.Primary
            : tile.IsTarget && !tile.IsMatched ? appearance.InfoAlertText
                : appearance.Border;
        return new ActionButton(tile.AccessibilityId)
        {
            Style = "bootstrap",
            IsEnabled = !tile.IsMatched && !state.IsChecking,
            FlexibleWidth = true,
            FlexibleHeight = true,
            FrameAlignment = "center",
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 6,
            PaddingBottom = 6,
            PaddingLeading = 6,
            PaddingTrailing = 6,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 2,
            // Source build dims every disabled tile to about half (whole board while checking, and
            // on top of 0.3 for a matched tile); measured in the p16 old-build captures.
            DisabledOpacity = 0.5,
            Opacity = tile.IsMatched ? 0.3 : 1,
            AccessibilityText = tile.IsMatched ? $"{tile.Text}, {Text(NativeMatchingText.Matched)}" : tile.Text,
            AccessibilitySelected = tile.IsSelected,
            Action = () => Fire(token => _presenter.TapAsync(tile.Id, token)),
            Children =
            [
                style.Text(tile.AccessibilityId + ".text", tile.Text, TextRole.Body1,
                    strong: tile.IsTarget, color: foreground),
            ],
        };
    }

    // Source VocabularyMatchingCompleteView: the heading at the leading edge, then the line, the
    // stats card (Matched in success, Misses in danger, 32 apart) and Play Again, each centred.
    private Surface Complete(NativeMatchingState state, AppStyle style)
    {
        var stats = new Surface("native.matching.complete.stats")
        {
            Axis = "horizontal",
            Spacing = 32,
            Children =
            [
                Stat(state.MatchedPairs, NativeMatchingText.Matched, AppTextTone.Success,
                    NativeMatchingAccess.CompleteMatched, style),
                Stat(state.Misses, NativeMatchingText.Misses, AppTextTone.Wrong,
                    NativeMatchingAccess.CompleteMisses, style),
            ],
        };
        // Source style.Card(stats, maxWidth: 320) (Features/Activities/VocabularyMatchingCompleteView.cs:36):
        // as wide as the page up to 320, centred, with the stats centred in it.
        var card = new Surface("native.matching.complete.card")
        {
            Alignment = "center",
            FlexibleWidth = true,
            MaxWidth = 320,
            FrameAlignment = "center",
            PaddingTop = LayoutMetrics.CardInset,
            PaddingBottom = LayoutMetrics.CardInset,
            PaddingLeading = LayoutMetrics.CardInset,
            PaddingTrailing = LayoutMetrics.CardInset,
            CornerRadius = 16,
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children = [stats],
        };
        return new Surface(NativeMatchingAccess.Complete)
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                new Surface("native.matching.complete.title.frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [style.Text("native.matching.complete.title", Text(NativeMatchingText.Congratulations),
                        TextRole.Title1, heading: true)],
                },
                AppStyle.CenteredRow("native.matching.complete.line.frame",
                    style.Text("native.matching.complete.line", Text(NativeMatchingText.AllPairsMatched),
                        TextRole.Body1, AppTextTone.Secondary)),
                AppStyle.CenteredRow("native.matching.complete.card.frame", card),
                AppStyle.CenteredRow("native.matching.complete.play.frame",
                    style.Button(NativeMatchingAccess.PlayAgain, Text(NativeMatchingText.PlayAgain),
                        () => Fire(_presenter.RestartAsync))),
            ],
        };
    }

    private static Surface Stat(int value, string labelKey, AppTextTone tone, string id, AppStyle style) =>
        new(id)
        {
            // The source VStack uses the default spacing, measured as 8 between these text roles.
            Spacing = 8,
            Alignment = "center",
            AccessibilityText = $"{Text(labelKey)} {value}",
            Children =
            [
                style.Text(id + ".value", value.ToString(CultureInfo.CurrentCulture), TextRole.Title2, tone),
                style.Text(id + ".label", Text(labelKey), TextRole.Small, AppTextTone.Secondary),
            ],
        };

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
