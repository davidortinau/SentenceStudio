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

    /// <summary>
    /// Source Notices: errors and warnings stay inline with Dismiss until the next action.
    /// Waits for Next runtime: a toast overlay (source scene toast). Until then success and info
    /// notices show inline as a caption, as on the Reading page.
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
        if (NativeMessages.LatestToast(state.Notices) is { } toast)
            children.Add(new Caption(NativeMessageAccess.Toast) { Value = toast.Format(Text) });
        return children.Count == 0 ? null
            : new Section(NativeMinimalPairsAccess.Notices) { Children = [.. children] };
    }

    internal static Progress Spinner(string id, string title) => new(id) { Title = title };
}

/// <summary>
/// The pair list (source MinimalPairsScreen.Render): the activity page on the Library stack, with
/// Create Pair as the toolbar's Add (+) and Delete asking first.
/// </summary>
/// <remarks>
/// Waits for Next runtime: Searchable (the system search field), SwipeRow (Study on the leading
/// edge, Delete on the trailing edge), R13 confirmationDialog/alert, a navigation subtitle, and
/// accessibility label/selected/speech language. Until then the search is a TextField, the count
/// is a caption, the row's ellipsis shows Study and Delete, and Delete asks in a small sheet.
/// </remarks>
internal sealed class MinimalPairsListComponent(NextApplicationController controller) : Component
{
    private const string Prefix = "native.minimalpairs";
    private string _search = string.Empty;
    private string? _expandedId;

    /// <summary>The source built a new screen on each open, so the search and expanded row start empty.</summary>
    internal void Reset()
    {
        _search = string.Empty;
        _expandedId = null;
    }

    private static string Text(string key) => MinimalPairsParts.Text(key);

    protected override Element Body()
    {
        var state = controller.PairsState;
        var list = state.List;
        var sections = new List<Element>();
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
            // Waits for Next runtime: navigation subtitle (source Subtitle "{n} pair(s)").
            sections.Add(new Section(Prefix + ".subtitle.section")
            {
                Children = [new Caption(Prefix + ".subtitle")
                {
                    Value = MinimalPairsParts.Format(NativeMinimalPairsText.PairCount, shown.Count)
                }],
            });
            // Waits for Next runtime: Searchable (source BrowserPage.PageSearch).
            sections.Add(new Section(Prefix + ".search.section")
            {
                Children = [new TextField(Prefix + ".search")
                {
                    Placeholder = Text(NativeMinimalPairsText.Search),
                    Value = _search,
                    Changed = OnSearch,
                }],
            });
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
                rows.AddRange(PairRow(pair, list));
            sections.Add(new Section(NativeMinimalPairsAccess.Pairs) { Children = [.. rows] });
        }

        var page = new Form(NativeMinimalPairsAccess.List)
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text(NativeMinimalPairsText.Title),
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
        // The root keeps one key on every path (the sheet), so the page updates in place.
        return DeleteSheet(pending is not null && list?.IsDeleting != true ? pending : null,
            new Toolbar(Prefix + ".toolbar")
            {
                Children = [page, new ToolbarItem(NativeMinimalPairsAccess.CreatePair + ".item")
                {
                    Placement = "primaryAction", Children = [add]
                }],
            });
    }

    private void OpenCreate() =>
        controller.RunPairsFromList((presenter, token) => presenter.OpenCreateAsync(token));

    /// <summary>
    /// Stands in for the source alert "Confirm Delete" / "Delete A vs B?" (R13): a small sheet
    /// with the title, the message, Delete (red) and Cancel. A swipe down cancels.
    /// </summary>
    private Sheet DeleteSheet(NativeMinimalPairItem? pending, Element page)
    {
        var danger = controller.Appearance.DangerButtonFill;
        void Cancel() => controller.RunPairs((presenter, token) => presenter.CancelDeleteAsync(token));
        return new Sheet(NativeMinimalPairsAccess.DeleteDialog)
        {
            Destination = pending is null ? null : new VStack(NativeMinimalPairsAccess.DeleteDialog + ".content")
            {
                Children =
                [
                    controller.Style.Text(NativeMinimalPairsAccess.DeleteDialog + ".title",
                        Text(NativeMinimalPairsText.ConfirmDelete), SourceTextRole.Title3, heading: true),
                    new Text(NativeMinimalPairsAccess.DeleteDialog + ".message")
                    {
                        Value = MinimalPairsParts.Format(NativeMinimalPairsText.DeleteMessage, pending.WordA, pending.WordB)
                    },
                    new ActionButton(NativeMinimalPairsAccess.DeleteConfirm)
                    {
                        Title = Text(NativeMinimalPairsText.Delete),
                        Role = "destructive",
                        Style = "borderedProminent",
                        TintLight = danger.Light,
                        TintDark = danger.Dark,
                        FullWidth = true,
                        Action = () => controller.RunPairs((presenter, token) => presenter.ConfirmDeleteAsync(token)),
                    },
                    new ActionButton(NativeMinimalPairsAccess.DeleteCancel)
                    {
                        Title = Text(NativeMinimalPairsText.Cancel),
                        Role = "cancel",
                        Style = "bordered",
                        FullWidth = true,
                        Action = Cancel,
                    },
                ],
            },
            Detents = "height:260",
            DragIndicator = "visible",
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
    /// in Mixed). Tap chooses it for Focus.
    /// </summary>
    private IEnumerable<Element> PairRow(NativeMinimalPairItem pair, NativeMinimalPairsListState list)
    {
        var style = controller.Style;
        var id = pair.AccessibilityId;
        var vs = Text(NativeMinimalPairsText.Vs);
        // Waits for Next runtime: accessibility speech language (source WithSpeechLanguage("ko-KR")).
        var lines = new List<Element>
        {
            new HStack(id + ".title")
            {
                Children =
                [
                    style.Text(id + ".a", pair.WordA, SourceTextRole.ListTitle),
                    style.Text(id + ".vs", vs, SourceTextRole.Small, NextTextTone.Secondary),
                    style.Text(id + ".b", pair.WordB, SourceTextRole.ListTitle),
                ],
            },
        };
        if (!string.IsNullOrEmpty(pair.ContrastLabel))
            lines.Add(style.Text(id + ".contrast", pair.ContrastLabel, SourceTextRole.Small, NextTextTone.Secondary));
        var content = new List<Element>
        {
            new Symbol(id + ".icon") { Name = "waveform" },
            new VStack(id + ".terms") { Children = [.. lines] },
            new Spacer(id + ".spacer"),
        };
        // Waits for Next runtime: accessibility selected/label and Hidden (source keeps the
        // checkmark's space with WithHidden); the checkmark shows only when chosen.
        if (list.IsHighlighted(pair.Id))
            content.Add(new Symbol(id + ".check") { Name = "checkmark" });
        yield return new HStack(id + ".row")
        {
            Children =
            [
                new Button(id)
                {
                    Action = () => controller.RunPairs((presenter, token) => presenter.SelectPairAsync(pair.Id, token)),
                    Children = [new HStack(id + ".label") { Children = [.. content] }],
                },
                // Waits for Next runtime: SwipeRow. Stands in for the row's swipe actions.
                new Button(NativeMinimalPairsAccess.PairSwipe(pair.Id))
                {
                    Action = () =>
                    {
                        _expandedId = _expandedId == pair.Id ? null : pair.Id;
                        Render("pairs-row-actions");
                    },
                    Children = [new Symbol(id + ".swipe.icon") { Name = "ellipsis.circle" }],
                },
            ],
        };
        if (_expandedId != pair.Id)
            yield break;
        var primary = controller.Appearance.Primary;
        var danger = controller.Appearance.Danger;
        yield return new ActionButton(NativeMinimalPairsAccess.PairStudy(pair.Id))
        {
            Title = Text(NativeMinimalPairsText.Study),
            Symbol = "graduationcap",
            TintLight = primary.Light,
            TintDark = primary.Dark,
            Action = () =>
            {
                _expandedId = null;
                controller.RunPairsFromList((presenter, token) => presenter.StudyPairAsync(pair.Id, token));
            },
        };
        // Red, not destructive: this one asks first (as the source swipe action).
        yield return new ActionButton(NativeMinimalPairsAccess.PairDelete(pair.Id))
        {
            Title = Text(NativeMinimalPairsText.Delete),
            Symbol = "trash",
            TintLight = danger.Light,
            TintDark = danger.Dark,
            Action = () =>
            {
                _expandedId = null;
                controller.RunPairsFromList((presenter, token) => presenter.RequestDeleteAsync(pair.Id, token));
            },
        };
    }
}

/// <summary>
/// The create page (source MinimalPairsScreen.RenderCreate): one grouped Form, Create as the
/// toolbar's action, each word a Section with its search field and the matching words as rows.
/// </summary>
/// <remarks>Waits for Next runtime: accessibility label/selected and speech language.</remarks>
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
                    Placeholder = NativeMinimalPairsText.ContrastPlaceholder,
                    Value = create.ContrastLabel,
                    Changed = controller.SetPairContrast,
                }],
            });
        }
        var form = new Form(NativeMinimalPairsAccess.Create)
        {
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
        return new Toolbar(NativeMinimalPairsAccess.Create + ".toolbar")
        {
            Children = [form, new ToolbarItem(NativeMinimalPairsAccess.CreateSubmit + ".item")
            {
                Placement = "primaryAction", Children = [submit]
            }],
        };
    }

    /// <summary>A word's search field and chosen word, then the matching words (only while searching).</summary>
    private IEnumerable<Element> WordSections(char slot, NativeMinimalPairsCreateState create)
    {
        var isA = slot == 'A';
        var head = new List<Element>
        {
            new TextField(isA ? NativeMinimalPairsAccess.SearchA : NativeMinimalPairsAccess.SearchB)
            {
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
                    new Symbol(id + ".icon") { Name = "checkmark.circle.fill" },
                    controller.Style.Text(id, chosen.Target, SourceTextRole.Body1, NextTextTone.Primary),
                ],
            });
        }
        yield return new Section((isA ? NativeMinimalPairsAccess.WordsA : NativeMinimalPairsAccess.WordsB) + ".head")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = Text(isA ? NativeMinimalPairsText.SelectFirstWord : NativeMinimalPairsText.SelectSecondWord),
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
            var line = new List<Element>
            {
                controller.Style.Text(id + ".text", $"{word.Target} — {word.Native}", SourceTextRole.Body1),
                new Spacer(id + ".spacer"),
            };
            if (word.Id == selectedId)
                line.Add(new Symbol(id + ".check") { Name = "checkmark" });
            yield return new Button(id)
            {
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
/// Waits for Next runtime: accessibility label/selected/speech language (the source tile says
/// "correct"/"incorrect" after Check Answer) and a stacking-when-too-wide row.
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
        return new Form(NativeMinimalPairsAccess.Session)
        {
            TabBarHidden = true,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text(NativeMinimalPairsText.Title),
            Children = [.. sections],
        };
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
                        Children =
                        [
                            new Symbol(NativeMinimalPairsAccess.CorrectCount + ".icon") { Name = "checkmark" },
                            style.Text(NativeMinimalPairsAccess.CorrectCount + ".value",
                                session.CorrectCount.ToString(CultureInfo.CurrentCulture), SourceTextRole.Title3,
                                NextTextTone.Success),
                        ],
                    },
                    new Spacer(NativeMinimalPairsAccess.Session + ".counts.spacer"),
                    new HStack(NativeMinimalPairsAccess.IncorrectCount)
                    {
                        Children =
                        [
                            new Symbol(NativeMinimalPairsAccess.IncorrectCount + ".icon") { Name = "xmark" },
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
            Children = [new Surface(NativeMinimalPairsAccess.Session + ".tiles.row")
            {
                Axis = "horizontal",
                Spacing = 12,
                Children =
                [
                    Tile(session.Left!, session, NativeMinimalPairsAccess.LeftTile),
                    Tile(session.Right!, session, NativeMinimalPairsAccess.RightTile),
                ],
            }],
        };
        yield return new Section(NativeMinimalPairsAccess.Session + ".actions")
        {
            Children =
            [
                new ActionButton(NativeMinimalPairsAccess.Replay)
                {
                    Title = Text(NativeMinimalPairsText.Replay),
                    Symbol = "speaker.wave.2",
                    Style = "bordered",
                    IsEnabled = session.CanReplay,
                    FullWidth = true,
                    Action = () => controller.RunPairs((presenter, token) => presenter.ReplayAsync(token)),
                },
                new ActionButton(NativeMinimalPairsAccess.CheckAnswer)
                {
                    Title = Text(NativeMinimalPairsText.CheckAnswer),
                    Style = "borderedProminent",
                    IsEnabled = session.CanCheck,
                    FullWidth = true,
                    Action = () => controller.RunPairs((presenter, token) => presenter.CheckAnswerAsync(token)),
                },
            ],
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
        return new Button(id)
        {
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
                            // A plain circle holds the place until the check shows: a symbol in
                            // the fill color would still be read by VoiceOver (no Hidden API on Next).
                            session.ShowsCheck(tile)
                                ? new Symbol(id + ".check")
                                {
                                    Name = "checkmark",
                                    ColorLight = check.Light,
                                    ColorDark = check.Dark,
                                }
                                : new Circle(id + ".check.space")
                                {
                                    Diameter = 17,
                                    FillLight = fill.Light,
                                    FillDark = fill.Dark,
                                },
                        ],
                    },
                    controller.Style.Text(id + ".term", tile.Term, SourceTextRole.Title2),
                ],
            }],
        };
    }

    private IEnumerable<Element> Summary(NativeMinimalPairsSessionState session)
    {
        var style = controller.Style;
        Element Line(string key, string value, NextTextTone tone, string id) => new HStack(id)
        {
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
            Children = [new ActionButton(NativeMinimalPairsAccess.Done)
            {
                Title = Text(NativeMinimalPairsText.Done),
                Style = "borderedProminent",
                FullWidth = true,
                Action = () => controller.RunPairs((presenter, token) => presenter.BackToListAsync(token)),
            }],
        };
    }
}
