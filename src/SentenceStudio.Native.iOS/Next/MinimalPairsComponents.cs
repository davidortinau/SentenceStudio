using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Pieces the Minimal Pairs pages share (source MinimalPairsScreen "Shared pieces").</summary>
internal static class MinimalPairsParts
{
    internal static string Text(string key) => NextApplicationController.Text(key);

    internal static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>Source SpeechLanguage: Korean words are read by the Korean voice.</summary>
    internal const string SpeechLanguage = "ko-KR";

    /// <summary>
    /// Source Notices: errors and warnings stay inline with Dismiss until the next action.
    /// Success and info notices show in the toast (<see cref="WithToast"/>).
    /// </summary>
    internal static Section? Notices(NextApplicationController controller, NativeMinimalPairsState state)
    {
        if (state.Notices.IsDefaultOrEmpty)
            return null;
        var style = controller.Style;
        var children = new List<Element>();
        var banners = NativeMessages.Banners(state.Notices);
        for (var index = 0; index < banners.Length; index++)
        {
            var banner = banners[index];
            var line = style.Text($"{NativeMinimalPairsAccess.Notice}.{index}", banner.Format(Text),
                SourceTextRole.Body1, banner.IsError ? NextTextTone.Danger : NextTextTone.Warning);
            children.Add(line);
        }
        if (banners.Length > 0)
            children.Add(new ActionButton(NativeMinimalPairsAccess.DismissNotices)
            {
                Title = Text(NativeMinimalPairsText.Dismiss),
                Symbol = "xmark",
                Action = () => controller.RunPairs((presenter, token) => presenter.DismissNoticesAsync(token)),
            });
        return children.Count == 0 ? null
            : new Section(NativeMinimalPairsAccess.Notices) { Children = [.. children] };
    }

    /// <summary>
    /// Source scene toast (SourceUiMessages.MessageToast): the newest success or info notice over
    /// the top of the page in the theme's success or info alert colours, for 3 s (source
    /// ToastService) or until tapped. The Toast stays mounted so the page keeps its identity;
    /// only the shown page presents it.
    /// </summary>
    internal static Toast WithToast(NextApplicationController controller, string key, bool shown, Element page) =>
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
internal sealed class MinimalPairsListComponent(NextApplicationController controller) : Component
{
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
                    controller.Style.Text(NativeMinimalPairsAccess.Error,
                        Text(state.ErrorKey ?? NativeMinimalPairsText.Unavailable),
                        SourceTextRole.Body1, NextTextTone.Danger),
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
                Children = [MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Loading, Text(NativeMinimalPairsText.Title))]
            });
        else if (list.IsEmpty)
            sections.Add(new Section(NativeMinimalPairsAccess.Empty)
            {
                RowBackgroundLight = NextRoles.Page,
                RowBackgroundDark = NextRoles.Page,
                Children =
                [
                    controller.Style.Text(Prefix + ".empty.text", Text(NativeMinimalPairsText.NoPairs),
                        SourceTextRole.Body1),
                    controller.Style.Button(NativeMinimalPairsAccess.CreateFirstPair,
                        Text(NativeMinimalPairsText.CreateFirstPair), OpenCreate),
                ],
            });
        else
        {
            var shown = ShownPairs(list);
            // Source Subtitle: "{n} pair(s)" the search shows, once the list has loaded.
            if (state.Phase == NativePhase.Ready)
                subtitle = MinimalPairsParts.Format(NativeMinimalPairsText.PairCount, shown.Count);
            var tools = new List<Element> { ModeRow(list) };
            tools.AddRange(StartRow(list));
            sections.Add(new Section(Prefix + ".tools") { Children = [.. tools] });
            var rows = new List<Element>();
            if (list.IsDeleting)
                rows.Add(MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Deleting, Text(NativeMinimalPairsText.Delete)));
            if (shown.Count == 0)
                rows.Add(controller.Style.Text(NativeMinimalPairsAccess.NoResults, Text(NativeMinimalPairsText.NoResults),
                    SourceTextRole.Body1, NextTextTone.Secondary));
            foreach (var pair in shown)
                rows.Add(PairRow(pair, list));
            sections.Add(new Section(NativeMinimalPairsAccess.Pairs) { Children = [.. rows] });
        }

        var page = new Form(NativeMinimalPairsAccess.List)
        {
            TitleDisplayMode = "inline",
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Page,
            RowBackgroundDark = NextRoles.Page,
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
    private IEnumerable<Element> StartRow(NativeMinimalPairsListState list)
    {
        var label = list.Mode == NativeMinimalPairsMode.Mixed
            ? MinimalPairsParts.Format(NativeMinimalPairsText.StartSessionCount, list.Pairs.Length)
            : Text(NativeMinimalPairsText.StartSession);
        var primary = controller.Appearance.Primary;
        yield return new ActionButton(NativeMinimalPairsAccess.StartSession)
        {
            Title = label,
            Symbol = "play.fill",
            IsEnabled = list.CanStart,
            TintLight = primary.Light,
            TintDark = primary.Dark,
            Action = () => controller.RunPairsFromList((presenter, token) => presenter.StartSessionAsync(token)),
        };
        if (list.Mode != NativeMinimalPairsMode.Focus)
            yield break;
        var chosen = list.Pairs.FirstOrDefault(pair => pair.Id == list.SelectedPairId);
        var note = chosen is null ? Text(NativeMinimalPairsText.SelectPairFirst)
            : $"{chosen.WordA} {Text(NativeMinimalPairsText.Vs)} {chosen.WordB}";
        yield return controller.Style.Text(NativeMinimalPairsAccess.StartSession + ".note", note,
            SourceTextRole.Small, NextTextTone.Secondary);
    }

    /// <summary>
    /// A pair row: its icon, "A vs B" and the contrast label, a checkmark when chosen (every pair
    /// in Mixed). Tap chooses it for Focus. Swipe right to Study it (Focus on that pair, then its
    /// session); swipe left for Delete, which asks first. No action runs on a full swipe.
    /// </summary>
    private Button PairRow(NativeMinimalPairItem pair, NativeMinimalPairsListState list)
    {
        var style = controller.Style;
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
                    style.Text(id + ".a", pair.WordA, SourceTextRole.ListTitle, speechLanguage: korean),
                    style.Text(id + ".vs", vs, SourceTextRole.Small, NextTextTone.Secondary),
                    style.Text(id + ".b", pair.WordB, SourceTextRole.ListTitle, speechLanguage: korean),
                ],
            },
        };
        if (!string.IsNullOrEmpty(pair.ContrastLabel))
            lines.Add(style.Text(id + ".contrast", pair.ContrastLabel, SourceTextRole.Small, NextTextTone.Secondary,
                lineLimit: 1));
        var highlighted = list.IsHighlighted(pair.Id);
        var primary = appearance.Primary;
        var label = string.IsNullOrEmpty(pair.ContrastLabel)
            ? $"{pair.WordA} {vs} {pair.WordB}" : $"{pair.WordA} {vs} {pair.WordB}. {pair.ContrastLabel}";
        var pairId = pair.Id;
        return new Button(id)
        {
            AccessibilityText = label,
            AccessibilitySelected = highlighted,
            SpeechLanguage = korean,
            // Red, not destructive: a destructive swipe action removes its row at once, and
            // this one asks first.
            SwipeActions =
            [
                new SwipeAction
                {
                    Identifier = "delete",
                    Title = Text(NativeMinimalPairsText.Delete),
                    AccessibilityText = $"{Text(NativeMinimalPairsText.Delete)} {label}",
                    AutomationId = NativeMinimalPairsAccess.PairDelete(pairId),
                    Symbol = "trash",
                    TintLight = appearance.DangerButtonFill.Light,
                    TintDark = appearance.DangerButtonFill.Dark,
                    Edge = "trailing",
                },
                new SwipeAction
                {
                    Identifier = "study",
                    Title = Text(NativeMinimalPairsText.Study),
                    AccessibilityText = $"{Text(NativeMinimalPairsText.Study)} {label}",
                    AutomationId = NativeMinimalPairsAccess.PairStudy(pairId),
                    Symbol = "graduationcap",
                    TintLight = primary.Light,
                    TintDark = primary.Dark,
                    Edge = "leading",
                },
            ],
            SwipeSelected = action =>
            {
                if (action == "delete")
                    controller.RunPairsFromList((presenter, token) => presenter.RequestDeleteAsync(pairId, token));
                else if (action == "study")
                    controller.RunPairsFromList((presenter, token) => presenter.StudyPairAsync(pairId, token));
            },
            Action = () => controller.RunPairs((presenter, token) => presenter.SelectPairAsync(pairId, token)),
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    new Symbol(id + ".icon") { Name = "waveform", ColorLight = primary.Light, ColorDark = primary.Dark, ImageScale = NextStyle.SourceImageScale },
                    new VStack(id + ".terms") { Children = [.. lines] },
                    new Spacer(id + ".spacer"),
                    // Source WithHidden: the checkmark keeps its place when the pair is not chosen
                    // (drawn in the row colour and hidden from VoiceOver; Symbol has no Opacity).
                    new Symbol(id + ".check")
                    {
                        Name = "checkmark",
                        ColorLight = highlighted ? primary.Light : NextRoles.Card,
                        ColorDark = highlighted ? primary.Dark : NextRoles.Card,
                        ImageScale = NextStyle.SourceImageScale,
                        AccessibilityHidden = !highlighted,
                    },
                ],
            }],
        };
    }
}

/// <summary>
/// The create page (source MinimalPairsScreen.RenderCreate): one grouped Form, Create as the
/// toolbar's action, each word a Section with its search field and the matching words as rows.
/// </summary>
internal sealed class MinimalPairsCreateComponent(NextApplicationController controller) : Component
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
                    Children = [controller.Style.Text(NativeMinimalPairsAccess.CreateError, Text(error),
                        SourceTextRole.Body1, NextTextTone.Danger)]
                });
            sections.AddRange(WordSections('A', create));
            sections.AddRange(WordSections('B', create));
            sections.Add(new Section(NativeMinimalPairsAccess.ContrastLabel + ".section")
            {
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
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
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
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
                    new Symbol(id + ".icon")
                    {
                        Name = "checkmark.circle.fill",
                        ColorLight = NextRoles.Primary,
                        ColorDark = NextRoles.Primary,
                        ImageScale = NextStyle.SourceImageScale,
                    },
                    controller.Style.Text(id, chosen.Target, SourceTextRole.Body1, NextTextTone.Primary,
                        speechLanguage: MinimalPairsParts.SpeechLanguage),
                ],
            });
        }
        yield return new Section((isA ? NativeMinimalPairsAccess.WordsA : NativeMinimalPairsAccess.WordsB) + ".head")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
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
            var primary = controller.Appearance.Primary;
            var line = new List<Element>
            {
                new Surface(id + ".text.frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [controller.Style.Text(id + ".text", $"{word.Target} — {word.Native}",
                        SourceTextRole.Body1, lineLimit: 1)],
                },
                // Source WithHidden: the checkmark keeps its place (row colour, hidden from VoiceOver).
                new Symbol(id + ".check")
                {
                    Name = "checkmark",
                    ColorLight = selected ? primary.Light : NextRoles.Card,
                    ColorDark = selected ? primary.Dark : NextRoles.Card,
                    ImageScale = NextStyle.SourceImageScale,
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
            yield return controller.Style.Text(NativeMinimalPairsAccess.RefineSearch + "." + char.ToLowerInvariant(slot),
                MinimalPairsParts.Format(NativeMinimalPairsText.RefineSearch, NativeMinimalPairsCreateState.MaxRows,
                    filtered.Length), SourceTextRole.Small, NextTextTone.Secondary);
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
internal sealed class MinimalPairsSessionComponent(NextApplicationController controller) : Component
{
    private static string Text(string key) => MinimalPairsParts.Text(key);

    protected override Element Body()
    {
        var state = controller.PairsState;
        var session = state.Session;
        var style = controller.Style;
        var sections = new List<Element>();
        if (MinimalPairsParts.Notices(controller, state) is { } notices)
            sections.Add(notices);
        if (session is null || session.IsInitializing)
            sections.Add(new Section(NativeMinimalPairsAccess.Session + ".loading.section")
            {
                Children = [MinimalPairsParts.Spinner(NativeMinimalPairsAccess.Loading, Text(NativeMinimalPairsText.Title))]
            });
        else if (session.ShowSummary)
            sections.AddRange(Summary(session));
        else if (!session.HasTrial)
            sections.Add(new Section(NativeMinimalPairsAccess.SessionEmpty)
            {
                Children =
                [
                    style.Text(NativeMinimalPairsAccess.SessionEmpty + ".text", Text(NativeMinimalPairsText.SessionNoPairs),
                        SourceTextRole.Body1, NextTextTone.Secondary),
                    new ActionButton(NativeMinimalPairsAccess.GoBack)
                    {
                        Title = Text(NativeMinimalPairsText.GoBack),
                        Style = "bordered",
                        Action = () => controller.RunPairs((presenter, token) => presenter.BackToListAsync(token)),
                    },
                ],
            });
        else
            sections.AddRange(Trial(session));
        return MinimalPairsParts.WithToast(controller, NativeMinimalPairsAccess.Session + ".toast",
            state.Page == NativeMinimalPairsPage.Session,
            new Form(NativeMinimalPairsAccess.Session)
            {
                TitleDisplayMode = "inline",
                TabBarHidden = true,
                BackgroundLight = NextRoles.Page,
                BackgroundDark = NextRoles.Page,
                RowBackgroundLight = NextRoles.Card,
                RowBackgroundDark = NextRoles.Card,
                Title = Text(NativeMinimalPairsText.Title),
                Children = [.. sections],
            });
    }

    private IEnumerable<Element> Trial(NativeMinimalPairsSessionState session)
    {
        var style = controller.Style;
        var appearance = controller.Appearance;
        var header = new List<Element>
        {
            style.Text(NativeMinimalPairsAccess.Trial,
                MinimalPairsParts.Format(NativeMinimalPairsText.Trial, session.TrialNumber, session.TotalTrials),
                SourceTextRole.Body2, NextTextTone.Secondary),
            new HStack(NativeMinimalPairsAccess.Session + ".counts")
            {
                Children =
                [
                    new HStack(NativeMinimalPairsAccess.CorrectCount)
                    {
                        AccessibilityText = $"{Text(NativeMinimalPairsText.Correct)} {session.CorrectCount}",
                        Children =
                        [
                            new Symbol(NativeMinimalPairsAccess.CorrectCount + ".icon")
                            {
                                Name = "checkmark",
                                ColorLight = NextRoles.Success,
                                ColorDark = NextRoles.Success,
                                ImageScale = NextStyle.SourceImageScale,
                            },
                            style.Text(NativeMinimalPairsAccess.CorrectCount + ".value",
                                session.CorrectCount.ToString(CultureInfo.CurrentCulture), SourceTextRole.Title3,
                                NextTextTone.Success),
                        ],
                    },
                    new Spacer(NativeMinimalPairsAccess.Session + ".counts.spacer"),
                    new HStack(NativeMinimalPairsAccess.IncorrectCount)
                    {
                        AccessibilityText = $"{Text(NativeMinimalPairsText.Incorrect)} {session.IncorrectCount}",
                        Children =
                        [
                            new Symbol(NativeMinimalPairsAccess.IncorrectCount + ".icon")
                            {
                                Name = "xmark",
                                ColorLight = NextRoles.Danger,
                                ColorDark = NextRoles.Danger,
                                ImageScale = NextStyle.SourceImageScale,
                            },
                            style.Text(NativeMinimalPairsAccess.IncorrectCount + ".value",
                                session.IncorrectCount.ToString(CultureInfo.CurrentCulture), SourceTextRole.Title3,
                                NextTextTone.Danger),
                        ],
                    },
                ],
            },
        };
        if (session.AudioNoticeKey is { } notice)
        {
            header.Add(style.Text(NativeMinimalPairsAccess.AudioNotice, Text(notice), SourceTextRole.Small,
                NextTextTone.Warning));
        }
        yield return new Section(NativeMinimalPairsAccess.Session + ".header") { Children = [.. header] };
        yield return new Section(NativeMinimalPairsAccess.Session + ".tiles")
        {
            RowBackgroundLight = NextRoles.Page,
            RowBackgroundDark = NextRoles.Page,
            // Source: each tile is at most 150 wide (WithFlexibleWidth(150, Center),
            // Features/Activities/MinimalPairsScreen.cs:713) and the pair is centred. The row
            // carries the cap, so the two tiles stay side by side in the centre.
            Children = [new Surface(NativeMinimalPairsAccess.Session + ".tiles.row")
            {
                Axis = "horizontal",
                Spacing = 12,
                FlexibleWidth = true,
                MaxWidth = 2 * 150 + 12,
                FrameAlignment = "center",
                Children =
                [
                    Tile(session.Left!, session, NativeMinimalPairsAccess.LeftTile),
                    Tile(session.Right!, session, NativeMinimalPairsAccess.RightTile),
                ],
            }],
        };
        yield return new Section(NativeMinimalPairsAccess.Session + ".actions")
        {
            // Source WithStackingWhenTooWide: side by side where both fit at their own widths.
            Children = [new FitStack(NativeMinimalPairsAccess.Session + ".actions.row")
            {
                Spacing = 12,
                Children =
                [
                    // Source MinimalPairsScreen.cs:660-667: a filled-secondary and a primary
                    // Bootstrap button with SetCustomButtonAvailability.
                    style.Button(NativeMinimalPairsAccess.Replay, Text(NativeMinimalPairsText.Replay),
                        () => controller.RunPairs((presenter, token) => presenter.ReplayAsync(token)),
                        NextButtonRole.Secondary, session.CanReplay, symbol: "speaker.wave.2",
                        accessibilityText: Text(NativeMinimalPairsText.Replay), customAvailability: true),
                    style.Button(NativeMinimalPairsAccess.CheckAnswer, Text(NativeMinimalPairsText.CheckAnswer),
                        () => controller.RunPairs((presenter, token) => presenter.CheckAnswerAsync(token)),
                        NextButtonRole.Primary, session.CanCheck, customAvailability: true),
                ],
            }],
        };
    }

    /// <summary>
    /// An answer tile: the target term only. Before Check Answer both tiles look the same except
    /// the chosen one; afterwards the source colours and the check icon appear on the answer.
    /// </summary>
    private Button Tile(NativeMinimalPairTile tile, NativeMinimalPairsSessionState session, string id)
    {
        var appearance = controller.Appearance;
        var mark = session.MarkFor(tile);
        var (border, fill) = mark switch
        {
            NativeMinimalPairTileMark.Selected => (appearance.Success, appearance.CardSurface),
            NativeMinimalPairTileMark.SelectedCorrect or NativeMinimalPairTileMark.Answer =>
                (appearance.InfoAlertBorder, appearance.InfoAlertFill),
            NativeMinimalPairTileMark.SelectedWrong => (appearance.DangerAlertBorder, appearance.DangerAlertFill),
            _ => (appearance.Border, appearance.CardSurface),
        };
        // The check keeps its place on both tiles; it shows only on the answer after Check Answer.
        var check = session.ShowsCheck(tile) ? appearance.InfoAlertText : fill;
        // The tile stays enabled after Check Answer so it keeps its colour; the presenter ignores
        // the tap (CanSelect is false).
        var label = mark switch
        {
            NativeMinimalPairTileMark.SelectedCorrect or NativeMinimalPairTileMark.Answer =>
                $"{tile.Term}. {Text(NativeMinimalPairsText.AnswerCorrect)}",
            NativeMinimalPairTileMark.SelectedWrong => $"{tile.Term}. {Text(NativeMinimalPairsText.AnswerIncorrect)}",
            _ => tile.Term,
        };
        return new Button(id)
        {
            AccessibilityText = label,
            AccessibilitySelected = session.SelectedWordId == tile.WordId,
            SpeechLanguage = MinimalPairsParts.SpeechLanguage,
            Style = "bootstrap",
            FlexibleWidth = true,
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
            Children = [new Surface(id + ".body")
            {
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                Spacing = 24,
                Children =
                [
                    new HStack(id + ".mark")
                    {
                        Children =
                        [
                            new Spacer(id + ".mark.gap"),
                            // A plain circle in the fill colour holds the place until the check
                            // shows (source: an empty 20 pt frame); the tile's label is what VoiceOver reads.
                            session.ShowsCheck(tile)
                                ? new Symbol(id + ".check")
                                {
                                    Name = "checkmark",
                                    ColorLight = check.Light,
                                    ColorDark = check.Dark,
                                    ImageScale = NextStyle.SourceImageScale,
                                }
                                : new Circle(id + ".check.space")
                                {
                                    Diameter = 17,
                                    FillLight = fill.Light,
                                    FillDark = fill.Dark,
                                },
                        ],
                    },
                    controller.Style.Text(id + ".term", tile.Term, SourceTextRole.Title2,
                        speechLanguage: MinimalPairsParts.SpeechLanguage),
                ],
            }],
        };
    }

    private IEnumerable<Element> Summary(NativeMinimalPairsSessionState session)
    {
        var style = controller.Style;
        Element Line(string key, string value, NextTextTone tone, string id) => new HStack(id)
        {
            AccessibilityText = $"{Text(key)} {value}",
            Children =
            [
                style.Text(id + ".label", Text(key), SourceTextRole.Body1),
                new Spacer(id + ".spacer"),
                style.Text(id + ".value", value, SourceTextRole.Title2, tone),
            ],
        };
        yield return new Section(NativeMinimalPairsAccess.Summary)
        {
            Children =
            [
                style.Text(NativeMinimalPairsAccess.Summary + ".title", Text(NativeMinimalPairsText.SessionSummary),
                    SourceTextRole.Title1, heading: true),
                Line(NativeMinimalPairsText.Correct, session.CorrectCount.ToString(CultureInfo.CurrentCulture),
                    NextTextTone.Success, NativeMinimalPairsAccess.SummaryCorrect),
                Line(NativeMinimalPairsText.Incorrect, session.IncorrectCount.ToString(CultureInfo.CurrentCulture),
                    NextTextTone.Danger, NativeMinimalPairsAccess.SummaryIncorrect),
                Line(NativeMinimalPairsText.Accuracy,
                    $"{session.Accuracy.ToString("F1", CultureInfo.CurrentCulture)}%",
                    NextTextTone.Body, NativeMinimalPairsAccess.SummaryAccuracy),
                Line(NativeMinimalPairsText.Duration,
                    MinimalPairsParts.Format(NativeMinimalPairsText.DurationValue, session.DurationMinutes),
                    NextTextTone.Body, NativeMinimalPairsAccess.SummaryDuration),
            ],
        };
        yield return new Section(NativeMinimalPairsAccess.Summary + ".actions")
        {
            // Source MinimalPairsScreen.cs:764-767: a centred Bootstrap primary button.
            Children = [NextStyle.CenteredRow(NativeMinimalPairsAccess.Done + ".row",
                style.Button(NativeMinimalPairsAccess.Done, Text(NativeMinimalPairsText.Done),
                    () => controller.RunPairs((presenter, token) => presenter.BackToListAsync(token))))],
        };
    }
}
