using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>Pieces the Minimal Pairs pages share (source MinimalPairsScreen "Shared pieces").</summary>
internal static class MinimalPairsParts
{
    internal static string Text(string key) => AppController.Text(key);

    internal static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>Source SpeechLanguage: Korean words are read by the Korean voice.</summary>
    internal const string SpeechLanguage = "ko-KR";

    /// <summary>
    /// Source Notices: errors and warnings stay inline with Dismiss until the next action.
    /// Success and info notices show in the toast (<see cref="WithToast"/>).
    /// </summary>
    internal static Section? Notices(AppController controller, NativeMinimalPairsState state) =>
        Banners(controller, state) is { } banners
            ? new Section(NativeMinimalPairsAccess.Notices) { Children = [banners] }
            : null;

    /// <summary>The inline error and warning banners, for a page that is not a form.</summary>
    internal static Element? Banners(AppController controller, NativeMinimalPairsState state)
    {
        if (state.Notices.IsDefaultOrEmpty)
            return null;
        return ActivityParts.Banners(NativeMinimalPairsAccess.Notices + ".banners", NativeMinimalPairsAccess.Notice,
                NativeMessages.Banners(state.Notices), controller.Style,
                () => controller.RunPairs((presenter, token) => presenter.DismissNoticesAsync(token)),
                NativeMinimalPairsAccess.DismissNotices, Text(NativeMinimalPairsText.Dismiss));
    }

    /// <summary>
    /// Source scene toast (SourceUiMessages.MessageToast): the newest success or info notice over
    /// the top of the page in the theme's success or info alert colours, for 3 s (source
    /// ToastService) or until tapped. The Toast stays mounted so the page keeps its identity;
    /// only the shown page presents it.
    /// </summary>
    internal static Element WithToast(AppController controller, string key, bool shown, Element page) =>
        controller.Style.MessageToast(key, shown ? controller.PairsToast : null, controller.ClosePairsToast, page);

    internal static Progress Spinner(string id, string title) => new(id) { Title = title };
}

/// <summary>
/// The pair list (source MinimalPairsScreen.Render): the activity page on the Library stack, with
/// Create Pair as the toolbar's Add (+) and Delete asking first.
/// </summary>
/// <remarks>
/// The page is searchable, "{n} pair(s)" is the navigation subtitle, and a row swipes right to
/// Study and left to Delete, which asks in the system alert, as the source does.
/// </remarks>
internal sealed class MinimalPairsListComponent(AppController controller) : Component
{
    private readonly ActivityWait _wait = new(controller.Redraw);

    private const string Prefix = "native.minimalpairs";
    private string _search = string.Empty;

    /// <summary>The source built a new screen on each open, so the search starts empty.</summary>
    internal void Reset() => _search = string.Empty;

    private int _session = -1;

    private static string Text(string key) => MinimalPairsParts.Text(key);

    protected override Element Body()
    {
        if (_session != controller.PairsSession)
        {
            _session = controller.PairsSession;
            _search = string.Empty;
        }
        var state = controller.PairsState;
        var list = state.List;
        var sections = new List<Element>();
        var subtitle = string.Empty;
        if (state.Page == NativeMinimalPairsPage.List && MinimalPairsParts.Notices(controller, state) is { } notices)
            sections.Add(notices);

        if (state.Phase is NativePhase.Blocked or NativePhase.Error)
            sections.Add(new Section(Prefix + ".error.section")
            {
                Children =
                [
                    controller.PageStyle.Text(NativeMinimalPairsAccess.Error,
                        Text(state.ErrorKey ?? NativeMinimalPairsText.Unavailable),
                        TextRole.Body1, AppTextTone.Danger),
                    new ActionButton(NativeMinimalPairsAccess.GoBack)
                    {
                        Title = Text(NativeMinimalPairsText.GoBack),
                        Style = "bordered",
                        Action = controller.CloseMinimalPairs,
                    },
                ],
            });
        else if (state.Phase is NativePhase.Idle or NativePhase.Loading || list is null || list.IsLoading)
            sections.Add(new Section(Prefix + ".loading.section")
            {
                Children =
                [
                    _wait.Said(NativeMinimalPairsAccess.Loading, Text("Common_Loading"), controller.Style),
                    .. _wait.Lines(NativeMinimalPairsAccess.Loading + ".row", 5, 28, ActivityWait.PageWidth(controller.Style) - 32),
                ]
            });
        else if (list.IsEmpty)
            sections.Add(new Section(NativeMinimalPairsAccess.Empty)
            {
                RowBackgroundLight = AppColors.Page.Light,
                RowBackgroundDark = AppColors.Page.Dark,
                Children =
                [
                    // Released app: one VStack (spacing 16, padding 24, full width) with Secondary text.
                    new Surface(Prefix + ".empty.stack")
                    {
                        Spacing = 16,
                        PaddingTop = 24, PaddingLeading = 24, PaddingBottom = 24, PaddingTrailing = 24,
                        FlexibleWidth = true,
                        Children =
                        [
                            controller.PageStyle.Text(Prefix + ".empty.text", Text(NativeMinimalPairsText.NoPairs),
                                TextRole.Body1, AppTextTone.Secondary),
                            controller.PageStyle.Button(NativeMinimalPairsAccess.CreateFirstPair,
                                Text(NativeMinimalPairsText.CreateFirstPair), OpenCreate),
                        ],
                    },
                ],
            });
        else
        {
            var shown = ShownPairs(list);
            // Source Subtitle: "{n} pair(s)" the search shows, once the list has loaded.
            if (state.Phase == NativePhase.Ready)
                subtitle = MinimalPairsParts.Format(NativeMinimalPairsText.PairCount, shown.Count);
            var tools = new List<Element> { ModeRow(list) };
            tools.Add(StartRow(list));
            sections.Add(new Section(Prefix + ".tools") { Children = [.. tools] });
            var rows = new List<Element>();
            if (list.IsDeleting)
                rows.Add(MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Deleting, Text(NativeMinimalPairsText.Delete)));
            if (shown.Count == 0)
                rows.Add(controller.PageStyle.Text(NativeMinimalPairsAccess.NoResults, Text(NativeMinimalPairsText.NoResults),
                    TextRole.Body1, AppTextTone.Secondary));
            foreach (var pair in shown)
                rows.Add(PairRow(pair, list));
            sections.Add(new Section(NativeMinimalPairsAccess.Pairs) { Children = [.. rows] });
        }

        var page = new Form(NativeMinimalPairsAccess.List)
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            Title = Text(NativeMinimalPairsText.Title),
            NavigationSubtitle = subtitle,
            // Source BrowserPage.PageSearch: the system search field, no tokens.
            SearchEnabled = true,
            // Source BrowserPage.SingleColumn: a plain native List, its search in the bottom
            // bar with the toolbar kept usable while searching.
            ListStyle = "plain",
            SearchPlacement = "bottomBar",
            SearchKeepsToolbar = true,
            SearchText = _search,
            SearchPrompt = Text(NativeMinimalPairsText.Search),
            SearchChanged = OnSearch,
            // Source activity pages on the Study stack hide the tab bar (WithTabBarHidden).
            TabBarHidden = controller.IsStudyPairsOpen,
            Children = [.. sections],
        };
        var ready = state.Phase == NativePhase.Ready && list is { IsLoading: false, IsDeleting: false };
        var add = new ActionButton(NativeMinimalPairsAccess.CreatePair)
        {
            Title = Text(NativeMinimalPairsText.CreatePair),
            Symbol = "plus",
            IsEnabled = ready,
            Action = OpenCreate,
        };
        var pending = state.Page == NativeMinimalPairsPage.List && controller.IsPairsOpen
            ? list?.PendingDelete : null;
        // The root keeps one key on every path (the alert), so the page updates in place.
        return DeleteAlert(pending is not null && list?.IsDeleting != true ? pending : null,
            MinimalPairsParts.WithToast(controller, Prefix + ".toast", state.Page == NativeMinimalPairsPage.List,
                new Toolbar(Prefix + ".toolbar")
                {
                    Children = [page, new ToolbarItem(NativeMinimalPairsAccess.CreatePair + ".item")
                    {
                        Placement = "primaryAction", Children = [add]
                    }],
                }));
    }

    private void OpenCreate() =>
        controller.RunPairsFromList((presenter, token) => presenter.OpenCreateAsync(token));

    /// <summary>
    /// Source alert "Confirm Delete" with "Delete A vs B?", Cancel and Delete (no roles, as the
    /// source does). Actions are "native.minimalpairs.delete.cancel" and ".confirm".
    /// </summary>
    private Alert DeleteAlert(NativeMinimalPairItem? pending, Element page)
    {
        void Cancel() => controller.RunPairs((presenter, token) => presenter.CancelDeleteAsync(token));
        return new Alert(NativeMinimalPairsAccess.DeleteDialog)
        {
            Title = Text(NativeMinimalPairsText.ConfirmDelete),
            Message = pending is null ? string.Empty
                : MinimalPairsParts.Format(NativeMinimalPairsText.DeleteMessage, pending.WordA, pending.WordB),
            IsPresented = pending is not null,
            Actions =
            [
                new DialogAction { Identifier = "cancel", Title = Text(NativeMinimalPairsText.Cancel) },
                new DialogAction { Identifier = "confirm", Title = Text(NativeMinimalPairsText.Delete) },
            ],
            Selected = id =>
            {
                if (id == "confirm")
                    controller.RunPairs((presenter, token) => presenter.ConfirmDeleteAsync(token));
                else
                    Cancel();
            },
            Dismissed = _ =>
            {
                if (controller.PairsState.List?.PendingDelete is not null)
                    Cancel();
            },
            Children = [page],
        };
    }

    private void OnSearch(string value)
    {
        if (string.Equals(_search, value, StringComparison.Ordinal))
            return;
        _search = value;
        Render("pairs-search");
    }

    /// <summary>The pairs whose words or contrast contain the search (case-insensitive).</summary>
    private List<NativeMinimalPairItem> ShownPairs(NativeMinimalPairsListState list)
    {
        var search = _search.Trim();
        return search.Length == 0 ? [.. list.Pairs]
            : [.. list.Pairs.Where(pair => pair.WordA.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || pair.WordB.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || pair.ContrastLabel?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true)];
    }

    /// <summary>Focus (one chosen pair) or Mixed (every pair), as a segmented picker.</summary>
    private Picker ModeRow(NativeMinimalPairsListState list) => new(NativeMinimalPairsAccess.ModeLabel)
    {
        SystemFont = true,
        Title = Text(NativeMinimalPairsText.Mode),
        Style = "segmented",
        Options =
        [
            new PickerOption { Value = "focus", Title = Text(NativeMinimalPairsText.Focus) },
            new PickerOption { Value = "mixed", Title = Text(NativeMinimalPairsText.Mixed) },
        ],
        Selection = list.Mode == NativeMinimalPairsMode.Focus ? "focus" : "mixed",
        Changed = value => controller.RunPairs((presenter, token) => presenter.SetModeAsync(
            value == "mixed" ? NativeMinimalPairsMode.Mixed : NativeMinimalPairsMode.Focus, token)),
    };

    /// <summary>
    /// Start Session (with the pair count in Mixed). In Focus a caption names the chosen pair, or
    /// says how to choose one while the button is disabled.
    /// </summary>
    private Element StartRow(NativeMinimalPairsListState list)
    {
        var label = list.Mode == NativeMinimalPairsMode.Mixed
            ? MinimalPairsParts.Format(NativeMinimalPairsText.StartSessionCount, list.Pairs.Length)
            : Text(NativeMinimalPairsText.StartSession);
        // Text and glyph colour: the readable primary, not the fill primary (dark on dark Sketchy and Flatly).
        var primary = controller.Appearance.PrimaryText;
        // Source: a plain Button(Label) with the primary foregroundColor, so SwiftUI dims it (not
        // grey) while disabled; in Focus the note sits under it in the same row (VStack spacing 2).
        Element start = new Button(NativeMinimalPairsAccess.StartSession)
        {
            Action = () => controller.RunPairsFromList((presenter, token) => presenter.StartSessionAsync(token)),
            Children =
            [
                new HStack(NativeMinimalPairsAccess.StartSession + ".label")
                {
                    Children =
                    [
                        new Symbol(NativeMinimalPairsAccess.StartSession + ".icon")
                        {
                            Name = "play.fill",
                            AccessibilityHidden = true,
                            ColorLight = primary.Light,
                            ColorDark = primary.Dark,
                        },
                        new Text(NativeMinimalPairsAccess.StartSession + ".title") { Value = label },
                    ],
                },
            ],
        };
        if (AppPalette.Resolve(primary.Light, primary.Dark) is { } ink)
            start = start.ForegroundStyle(ink);
        start = start.Frame(minHeight: LayoutMetrics.MinimumTouchHeight, alignment: Alignment.Leading);
        if (!list.CanStart)
            start = start.Disabled(true);
        if (list.Mode != NativeMinimalPairsMode.Focus)
            return start;
        var chosen = list.Pairs.FirstOrDefault(pair => pair.Id == list.SelectedPairId);
        var note = chosen is null ? Text(NativeMinimalPairsText.SelectPairFirst)
            : $"{chosen.WordA} {Text(NativeMinimalPairsText.Vs)} {chosen.WordB}";
        return new VStack(NativeMinimalPairsAccess.StartSession + ".row")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Children =
            [
                start,
                controller.PageStyle.Text(NativeMinimalPairsAccess.StartSession + ".note", note,
                    TextRole.Small, AppTextTone.Secondary),
            ],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
    }

    /// <summary>
    /// A pair row: its icon, "A vs B" and the contrast label, a checkmark when chosen (every pair
    /// in Mixed). Tap chooses it for Focus. Swipe right to Study it (Focus on that pair, then its
    /// session); swipe left for Delete, which asks first. No action runs on a full swipe.
    /// </summary>
    private Element PairRow(NativeMinimalPairItem pair, NativeMinimalPairsListState list)
    {
        var style = controller.PageStyle;
        var appearance = controller.Appearance;
        var id = pair.AccessibilityId;
        var vs = Text(NativeMinimalPairsText.Vs);
        var korean = MinimalPairsParts.SpeechLanguage;
        var lines = new List<Element>
        {
            new Surface(id + ".title")
            {
                Axis = "horizontal",
                Spacing = 6,
                Children =
                [
                    style.Text(id + ".a", pair.WordA, TextRole.ListTitle, speechLanguage: korean),
                    style.Text(id + ".vs", vs, TextRole.Small, AppTextTone.Secondary),
                    style.Text(id + ".b", pair.WordB, TextRole.ListTitle, speechLanguage: korean),
                ],
            },
        };
        if (!string.IsNullOrEmpty(pair.ContrastLabel))
            lines.Add(style.Text(id + ".contrast", pair.ContrastLabel, TextRole.Small, AppTextTone.Secondary,
                lineLimit: 1));
        var highlighted = list.IsHighlighted(pair.Id);
        var swipe = appearance.SwipeFill;
        var primaryText = appearance.PrimaryText;
        var label = string.IsNullOrEmpty(pair.ContrastLabel)
            ? $"{pair.WordA} {vs} {pair.WordB}" : $"{pair.WordA} {vs} {pair.WordB}. {pair.ContrastLabel}";
        var pairId = pair.Id;
        Element row = new Button(id)
        {
            AccessibilityText = label,
            AccessibilitySelected = highlighted,
            SpeechLanguage = korean,
            Action = () => controller.RunPairs((presenter, token) => presenter.SelectPairAsync(pairId, token)),
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    new AppSymbol(id + ".icon") { Name = "waveform", ColorLight = primaryText.Light, ColorDark = primaryText.Dark, ImageScale = AppStyle.SourceImageScale },
                    new VStack(id + ".terms") { Alignment = HorizontalAlignment.Leading, Spacing = 4, Children = [.. lines] },
                    new Spacer(id + ".spacer"),
                    // Source WithHidden: the checkmark keeps its place when the pair is not chosen.
                    new AppSymbol(id + ".check")
                    {
                        Name = "checkmark",
                        ColorLight = primaryText.Light,
                        ColorDark = primaryText.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                        Opacity = highlighted ? 1 : 0,
                        AccessibilityHidden = !highlighted,
                    },
                ],
            }],
        };
        // Red, not destructive: a destructive swipe action removes its row at once, and this one asks first.
        return row
            .SwipeActions(HorizontalEdge.Trailing, false,
                AppSwipe.Action(NativeMinimalPairsAccess.PairDelete(pairId), Text(NativeMinimalPairsText.Delete), "trash",
                    appearance.DangerButtonFill.Light, appearance.DangerButtonFill.Dark,
                    () => controller.RunPairsFromList((presenter, token) => presenter.RequestDeleteAsync(pairId, token)),
                    accessibilityText: $"{Text(NativeMinimalPairsText.Delete)} {label}"))
            .SwipeActions(HorizontalEdge.Leading, false,
                AppSwipe.Action(NativeMinimalPairsAccess.PairStudy(pairId), Text(NativeMinimalPairsText.Study), "graduationcap",
                    swipe.Light, swipe.Dark,
                    () => controller.RunPairsFromList((presenter, token) => presenter.StudyPairAsync(pairId, token)),
                    accessibilityText: $"{Text(NativeMinimalPairsText.Study)} {label}"));
    }
}

/// <summary>
/// The create page (source MinimalPairsScreen.RenderCreate): one grouped Form, Create as the
/// toolbar's action, each word a Section with its search field and the matching words as rows.
/// </summary>
internal sealed class MinimalPairsCreateComponent(AppController controller) : Component
{
    private static string Text(string key) => MinimalPairsParts.Text(key);

    protected override Element Body()
    {
        var state = controller.PairsState;
        var create = state.Create;
        var sections = new List<Element>();
        if (create is null || create.IsLoading)
            sections.Add(new Section(NativeMinimalPairsAccess.Create + ".loading.section")
            {
                Children = [MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Loading, Text(NativeMinimalPairsText.CreateTitle))]
            });
        else
        {
            var notices = new List<Element>();
            if (create.IsSaving)
                notices.Add(MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Create + ".saving", Text(NativeMinimalPairsText.Create)));
            if (notices.Count > 0)
                sections.Add(new Section(NativeMinimalPairsAccess.Create + ".progress") { Children = [.. notices] });
            if (MinimalPairsParts.Notices(controller, state) is { } banners)
                sections.Add(banners);
            if (create.ErrorKey is { } error)
                sections.Add(new Section(NativeMinimalPairsAccess.CreateError + ".section")
                {
                    Children = [controller.PageStyle.Text(NativeMinimalPairsAccess.CreateError, Text(error),
                        TextRole.Body1, AppTextTone.Danger)]
                });
            sections.AddRange(WordSections('A', create));
            sections.AddRange(WordSections('B', create));
            sections.Add(new Section(NativeMinimalPairsAccess.ContrastLabel + ".section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = Text(NativeMinimalPairsText.ContrastLabel),
                Children = [new TextField(NativeMinimalPairsAccess.ContrastLabel)
                {
                    AccessibilityText = Text(NativeMinimalPairsText.ContrastLabel),
                    Placeholder = NativeMinimalPairsText.ContrastPlaceholder,
                    Value = create.ContrastLabel,
                    Changed = controller.SetPairContrast,
                }],
            });
        }
        var form = new Form(NativeMinimalPairsAccess.Create)
        {
            ScrollDismissesKeyboard = "interactively",
            TitleDisplayMode = "inline",
            // Source ApplicationScene.Library.cs:430. In a regular width the Library split keeps the
            // tab bar; on the Study stack (an activity) it hides in all widths.
            TabBarHidden = true,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Title = Text(NativeMinimalPairsText.CreateTitle),
            Children = [.. sections],
        };
        var submit = new ActionButton(NativeMinimalPairsAccess.CreateSubmit)
        {
            Title = Text(NativeMinimalPairsText.Create),
            IsEnabled = create?.CanCreate == true,
            Action = () => controller.RunPairs((presenter, token) => presenter.CreatePairAsync(token)),
        };
        return MinimalPairsParts.WithToast(controller, NativeMinimalPairsAccess.Create + ".toast",
            state.Page == NativeMinimalPairsPage.Create,
            new Toolbar(NativeMinimalPairsAccess.Create + ".toolbar")
            {
                Children = [form, new ToolbarItem(NativeMinimalPairsAccess.CreateSubmit + ".item")
                {
                    Placement = "primaryAction", Children = [submit]
                }],
            });
    }

    /// <summary>A word's search field and chosen word, then the matching words (only while searching).</summary>
    private IEnumerable<Element> WordSections(char slot, NativeMinimalPairsCreateState create)
    {
        var isA = slot == 'A';
        var title = Text(isA ? NativeMinimalPairsText.SelectFirstWord : NativeMinimalPairsText.SelectSecondWord);
        var head = new List<Element>
        {
            new TextField(isA ? NativeMinimalPairsAccess.SearchA : NativeMinimalPairsAccess.SearchB)
            {
                AccessibilityText = $"{title}. {Text(NativeMinimalPairsText.SearchVocabulary)}",
                Placeholder = Text(NativeMinimalPairsText.SearchVocabulary),
                Value = isA ? create.SearchA : create.SearchB,
                Changed = value => controller.SetPairSearch(slot, value),
            },
        };
        if ((isA ? create.WordA : create.WordB) is { } chosen)
        {
            var id = isA ? NativeMinimalPairsAccess.SelectedA : NativeMinimalPairsAccess.SelectedB;
            head.Add(new HStack(id + ".row")
            {
                Children =
                [
                    new AppSymbol(id + ".icon")
                    {
                        Name = "checkmark.circle.fill",
                        ColorLight = AppColors.PrimaryText.Light,
                        ColorDark = AppColors.PrimaryText.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                    },
                    controller.PageStyle.Text(id, chosen.Target, TextRole.Body1, AppTextTone.Primary,
                        speechLanguage: MinimalPairsParts.SpeechLanguage),
                ],
            });
        }
        yield return new Section((isA ? NativeMinimalPairsAccess.WordsA : NativeMinimalPairsAccess.WordsB) + ".head")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = title,
            Children = [.. head],
        };
        yield return new Section(isA ? NativeMinimalPairsAccess.WordsA : NativeMinimalPairsAccess.WordsB)
        {
            Children = [.. WordRows(slot, create)],
        };
    }

    private IEnumerable<Element> WordRows(char slot, NativeMinimalPairsCreateState create)
    {
        var search = slot == 'A' ? create.SearchA : create.SearchB;
        if (string.IsNullOrWhiteSpace(search))
            yield break;
        var filtered = create.Filter(search);
        var selectedId = slot == 'A' ? create.WordAId : create.WordBId;
        foreach (var word in filtered.Take(NativeMinimalPairsCreateState.MaxRows))
        {
            var id = NativeMinimalPairsAccess.WordOption(slot, word.Id);
            var selected = word.Id == selectedId;
            var primary = controller.Appearance.PrimaryText;
            var line = new List<Element>
            {
                new Surface(id + ".text.frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [controller.PageStyle.Text(id + ".text", $"{word.Target} — {word.Native}",
                        TextRole.Body1, lineLimit: 1)],
                },
                // Source WithHidden: the checkmark keeps its place when the word is not chosen.
                new AppSymbol(id + ".check")
                {
                    Name = "checkmark",
                    ColorLight = primary.Light,
                    ColorDark = primary.Dark,
                    ImageScale = AppStyle.SourceImageScale,
                    Opacity = selected ? 1 : 0,
                    AccessibilityHidden = !selected,
                },
            };
            yield return new Button(id)
            {
                AccessibilityText = $"{word.Target}, {word.Native}",
                AccessibilitySelected = selected,
                Action = () => controller.RunPairs((presenter, token) =>
                    presenter.SelectWordAsync(slot, word.Id, token, clearSearch: true)),
                Children = [new HStack(id + ".label") { Children = [.. line] }],
            };
        }
        if (filtered.Length > NativeMinimalPairsCreateState.MaxRows)
            yield return controller.PageStyle.Text(NativeMinimalPairsAccess.RefineSearch + "." + char.ToLowerInvariant(slot),
                MinimalPairsParts.Format(NativeMinimalPairsText.RefineSearch, NativeMinimalPairsCreateState.MaxRows,
                    filtered.Length), TextRole.Small, AppTextTone.Secondary);
    }
}

/// <summary>
/// The listening session (source MinimalPairsScreen.RenderSession): trial header and counts, two
/// answer tiles that show only the target term, Replay and Check Answer, then the summary.
/// </summary>
/// <remarks>
/// After Check Answer the tile's VoiceOver label says "correct" or "incorrect", as the source does.
/// Replay and Check Answer sit side by side where both fit and stack where they do not (issue 463).
/// </remarks>
internal sealed class MinimalPairsSessionComponent(AppController controller) : Component
{
    private readonly ActivityWait _wait = new(controller.Redraw);

    private static string Text(string key) => MinimalPairsParts.Text(key);

    protected override Element Body()
    {
        var state = controller.PairsState;
        var session = state.Session;
        var style = controller.Style;
        // Source RenderSession: a scrolling page (MinimalPairsScreen.cs:799-807), not a form.
        var items = new List<Element>();
        if (MinimalPairsParts.Banners(controller, state) is { } banners)
            items.Add(banners);
        if (session is null || session.IsInitializing)
        {
            var wide = ActivityWait.PageWidth(style);
            items.Add(_wait.Said(NativeMinimalPairsAccess.Loading, Text("Common_Loading"), style));
            items.Add(AppStyle.CenteredRow(NativeMinimalPairsAccess.Loading + ".tiles.frame", _wait.Row(NativeMinimalPairsAccess.Loading + ".tiles", 2, 150, Math.Min(wide, 316), 16, 16)));
            items.Add(_wait.Block(NativeMinimalPairsAccess.Loading + ".check", wide, LayoutMetrics.MinimumTouchHeight, style.Appearance.ButtonRadius));
        }
        else if (session.ShowSummary)
            items.Add(Summary(session));
        else if (!session.HasTrial)
            items.Add(new Surface(NativeMinimalPairsAccess.SessionEmpty)
            {
                Spacing = 16,
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                PaddingTop = 24,
                PaddingLeading = 24,
                PaddingBottom = 24,
                PaddingTrailing = 24,
                Children =
                [
                    style.Text(NativeMinimalPairsAccess.SessionEmpty + ".text", Text(NativeMinimalPairsText.SessionNoPairs),
                        TextRole.Body1, AppTextTone.Secondary),
                    style.Button(NativeMinimalPairsAccess.GoBack, Text(NativeMinimalPairsText.GoBack),
                        () => controller.RunPairs((presenter, token) => presenter.BackToListAsync(token)),
                        AppButtonRole.Secondary),
                ],
            });
        else
            items.AddRange(Trial(session));
        return MinimalPairsParts.WithToast(controller, NativeMinimalPairsAccess.Session + ".toast",
            state.Page == NativeMinimalPairsPage.Session,
            ActivityParts.Page(NativeMinimalPairsAccess.Session, NativeMinimalPairsAccess.Session + ".content",
                Text(NativeMinimalPairsText.Title), items, style));
    }

    private IEnumerable<Element> Trial(NativeMinimalPairsSessionState session)
    {
        var style = controller.Style;
        var header = new List<Element>
        {
            style.Text(NativeMinimalPairsAccess.Trial,
                MinimalPairsParts.Format(NativeMinimalPairsText.Trial, session.TrialNumber, session.TotalTrials),
                TextRole.Body2, AppTextTone.Secondary),
            new HStack(NativeMinimalPairsAccess.Session + ".counts")
            {
                Spacing = 24,
                Children =
                [
                    new HStack(NativeMinimalPairsAccess.CorrectCount)
                    {
                        AccessibilityText = $"{Text(NativeMinimalPairsText.Correct)} {session.CorrectCount}",
                        Children =
                        [
                            new AppSymbol(NativeMinimalPairsAccess.CorrectCount + ".icon")
                            {
                                Name = "checkmark",
                                ColorLight = AppColors.Success.Light,
                                ColorDark = AppColors.Success.Dark,
                                ImageScale = AppStyle.SourceImageScale,
                            },
                            style.Text(NativeMinimalPairsAccess.CorrectCount + ".value",
                                session.CorrectCount.ToString(CultureInfo.CurrentCulture), TextRole.Title3,
                                AppTextTone.Success),
                        ],
                    },
                    new HStack(NativeMinimalPairsAccess.IncorrectCount)
                    {
                        AccessibilityText = $"{Text(NativeMinimalPairsText.Incorrect)} {session.IncorrectCount}",
                        Children =
                        [
                            new AppSymbol(NativeMinimalPairsAccess.IncorrectCount + ".icon")
                            {
                                Name = "xmark",
                                ColorLight = AppColors.Wrong.Light,
                                ColorDark = AppColors.Wrong.Dark,
                                ImageScale = AppStyle.SourceImageScale,
                            },
                            style.Text(NativeMinimalPairsAccess.IncorrectCount + ".value",
                                session.IncorrectCount.ToString(CultureInfo.CurrentCulture), TextRole.Title3,
                                AppTextTone.Wrong),
                        ],
                    },
                ],
            },
        };
        if (session.AudioNoticeKey is { } notice)
            header.Add(style.Text(NativeMinimalPairsAccess.AudioNotice, Text(notice), TextRole.Small,
                AppTextTone.Warning));
        // Source: a centred header column, 8 apart (MinimalPairsScreen.cs:639-644).
        yield return new Surface(NativeMinimalPairsAccess.Session + ".header")
        {
            Spacing = 8,
            Alignment = "center",
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [.. header],
        };
        // Source: two tiles 24 apart, padded 24 at the sides, each at most 150 wide (lines 646-652, 713).
        yield return new Surface(NativeMinimalPairsAccess.Session + ".tiles")
        {
            Axis = "horizontal",
            Spacing = 24,
            FlexibleWidth = true,
            FrameAlignment = "center",
            PaddingTop = 24,
            PaddingBottom = 24,
            Children =
            [
                Tile(session.Left!, session, NativeMinimalPairsAccess.LeftTile),
                Tile(session.Right!, session, NativeMinimalPairsAccess.RightTile),
            ],
        };
        // Source WithStackingWhenTooWide (issue 463): side by side where both fit, centred.
        yield return new Surface(NativeMinimalPairsAccess.Session + ".actions")
        {
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [new AppFitStack(NativeMinimalPairsAccess.Session + ".actions.row")
            {
                Spacing = 12,
                Children =
                [
                    style.Button(NativeMinimalPairsAccess.Replay, Text(NativeMinimalPairsText.Replay),
                        () => controller.RunPairs((presenter, token) => presenter.ReplayAsync(token)),
                        AppButtonRole.Secondary, session.CanReplay, symbol: "speaker.wave.2",
                        accessibilityText: Text(NativeMinimalPairsText.Replay), customAvailability: true),
                    style.Button(NativeMinimalPairsAccess.CheckAnswer, Text(NativeMinimalPairsText.CheckAnswer),
                        () => controller.RunPairs((presenter, token) => presenter.CheckAnswerAsync(token)),
                        AppButtonRole.Primary, session.CanCheck, customAvailability: true),
                ],
            }],
        };
    }

    /// <summary>
    /// An answer tile: the target term only. Before Check Answer both tiles look the same except
    /// the chosen one; afterwards the source colours and the check icon appear on the answer.
    /// </summary>
    private ActionButton Tile(NativeMinimalPairTile tile, NativeMinimalPairsSessionState session, string id)
    {
        var (appearance, style) = (controller.Appearance, controller.Style);
        var mark = session.MarkFor(tile);
        var (border, fill) = mark switch
        {
            NativeMinimalPairTileMark.Selected => (appearance.Success, appearance.CardSurface),
            NativeMinimalPairTileMark.SelectedCorrect or NativeMinimalPairTileMark.Answer =>
                (appearance.InfoAlertBorder, appearance.InfoAlertFill),
            NativeMinimalPairTileMark.SelectedWrong => (style.AnswerColors(false).Border, style.AnswerColors(false).Fill),
            _ => (appearance.Border, appearance.CardSurface),
        };
        var check = appearance.InfoAlertText;
        var label = mark switch
        {
            NativeMinimalPairTileMark.SelectedCorrect or NativeMinimalPairTileMark.Answer =>
                $"{tile.Term}. {Text(NativeMinimalPairsText.AnswerCorrect)}",
            NativeMinimalPairTileMark.SelectedWrong => $"{tile.Term}. {Text(NativeMinimalPairsText.AnswerIncorrect)}",
            _ => tile.Term,
        };
        // Source Tile: VStack(HStack(gap, check or a 20 pt placeholder), 24 pt gap, term, 24 pt gap)
        // with default spacing; the plain button is disabled (and so dimmed) after Check Answer.
        Element Gap(string key, double height) => new VStack(id + key) { Children = [] }.Frame(minHeight: height);
        return new ActionButton(id)
        {
            AccessibilityText = label,
            AccessibilitySelected = session.SelectedWordId == tile.WordId,
            SpeechLanguage = MinimalPairsParts.SpeechLanguage,
            Style = "bootstrap",
            IsEnabled = session.CanSelect,
            FlexibleWidth = true,
            MaxWidth = 150,
            FrameAlignment = "center",
            MinHeight = 150,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 8,
            PaddingTrailing = 8,
            CornerRadius = 16,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 3,
            Action = () =>
            {
                if (controller.PairsState.Session is { CanSelect: true })
                    controller.RunPairs((presenter, token) => presenter.SelectAnswerAsync(tile.WordId, token));
            },
            Children = [new VStack(id + ".body")
            {
                Children =
                [
                    new HStack(id + ".mark")
                    {
                        Children =
                        [
                            new Spacer(id + ".mark.gap"),
                            session.ShowsCheck(tile)
                                ? new AppSymbol(id + ".check")
                                {
                                    Name = "checkmark",
                                    ColorLight = check.Light,
                                    ColorDark = check.Dark,
                                    ImageScale = AppStyle.SourceImageScale,
                                }
                                : mark == NativeMinimalPairTileMark.SelectedWrong
                                    ? AppStyle.Glyph(id + ".cross", "xmark", appearance.Wrong, imageScale: AppStyle.SourceImageScale)
                                    : Gap(".check.space", 20),
                        ],
                    }.Frame(maxWidth: double.PositiveInfinity, minHeight: 20),
                    Gap(".top", 24),
                    new Surface(id + ".term.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "center",
                        Children = [controller.Style.Text(id + ".term", tile.Term, TextRole.Title2,
                            speechLanguage: MinimalPairsParts.SpeechLanguage)],
                    },
                    Gap(".bottom", 24),
                ],
            }],
        };
    }

    private Surface Summary(NativeMinimalPairsSessionState session)
    {
        var style = controller.Style;
        Element Line(string key, string value, AppTextTone tone, string id) => new HStack(id)
        {
            Spacing = 8,
            AccessibilityText = $"{Text(key)} {value}",
            Children =
            [
                style.Text(id + ".label", Text(key), TextRole.Body1),
                style.Text(id + ".value", value, TextRole.Title2, tone),
            ],
        };
        // Source: the lines are one leading column, centred in the card.
        var lines = new Surface(NativeMinimalPairsAccess.Summary + ".lines")
        {
            Spacing = 16,
            Children =
            [
            Line(NativeMinimalPairsText.Correct, session.CorrectCount.ToString(CultureInfo.CurrentCulture),
                AppTextTone.Success, NativeMinimalPairsAccess.SummaryCorrect),
            Line(NativeMinimalPairsText.Incorrect, session.IncorrectCount.ToString(CultureInfo.CurrentCulture),
                AppTextTone.Wrong, NativeMinimalPairsAccess.SummaryIncorrect),
            Line(NativeMinimalPairsText.Accuracy, $"{session.Accuracy.ToString("F1", CultureInfo.CurrentCulture)}%",
                AppTextTone.Body, NativeMinimalPairsAccess.SummaryAccuracy),
            Line(NativeMinimalPairsText.Duration,
                MinimalPairsParts.Format(NativeMinimalPairsText.DurationValue, session.DurationMinutes),
                AppTextTone.Body, NativeMinimalPairsAccess.SummaryDuration),
            ],
        };
        var card = style.Card(NativeMinimalPairsAccess.Summary + ".card", [lines], maxWidth: 360, alignment: "center");
        // Source Summary (MinimalPairsScreen.cs:740-770): a centred column of title, card and Done.
        return new Surface(NativeMinimalPairsAccess.Summary)
        {
            Spacing = 24,
            Alignment = "center",
            FlexibleWidth = true,
            FrameAlignment = "center",
            PaddingTop = 24,
            PaddingBottom = 24,
            Children =
            [
                style.Text(NativeMinimalPairsAccess.Summary + ".title", Text(NativeMinimalPairsText.SessionSummary),
                    TextRole.Title1, heading: true),
                card,
                style.Button(NativeMinimalPairsAccess.Done, Text(NativeMinimalPairsText.Done),
                    () => controller.RunPairs((presenter, token) => presenter.BackToListAsync(token))),
            ],
        };
    }
}
