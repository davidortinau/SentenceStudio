using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Diary (source DiaryScreen): the list is the activity page; today's editor and the entry
// viewer are a child page pushed on the same Study stack, so Back returns to the list and the
// list's Back returns to Study.
internal sealed class DiaryComponent : Component, IActivityPage, IActivityWithChildPage
{
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeDiaryPresenter _presenter;
    private readonly DiaryChildPage _child;
    private NativeDiaryState _state = new(NativePhase.Loading);
    private bool _childDismissed;
    private bool _editorFocused;
    private long _toastClosedId;

    internal DiaryComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeDiaryPresenter>();
        _presenter.StateChanged += OnStateChanged;
        _child = new DiaryChildPage(this);
    }

    public string TitleKey => NativeDiaryText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        Apply(await _presenter.OpenAsync(launch, cancellationToken));

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        Apply(await _presenter.ExitAsync(cancellationToken));

    private bool HasChildPage => !_childDismissed && _state.Destination == NativeDestination.Activity
        && _state.Phase == NativePhase.Ready && _state.Page != NativeDiaryPage.List;

    public Element? ChildPage(string hostId) =>
        // A new host for each page kind, so the editor and the viewer never share nodes.
        HasChildPage ? new ComponentHost($"{hostId}.{_state.Page}", _child) : null;

    public void OnChildPopped()
    {
        if (!HasChildPage)
            return;
        _childDismissed = true;
        _editorFocused = false;
        _host.Publish();
        Fire(_presenter.BackToListAsync);
    }

    public void RenderChildPage(string reason)
    {
        if (HasChildPage && _child.IsMounted)
            _child.Render(reason);
    }

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeDiaryState state)
    {
        Apply(state);
        _host.Publish();
    }

    private void Apply(NativeDiaryState state)
    {
        _state = state;
        if (state.Page == NativeDiaryPage.List)
            _childDismissed = false;
    }

    // Commands bypass the controller's busy gate so AI calls never disable Back; the presenter
    // serializes them.
    private void Fire(Func<CancellationToken, Task<NativeDiaryState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeDiaryState>> action)
    {
        try
        {
            Apply(await action(_host.Lifetime));
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Next Diary action failed.");
            Apply(_state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] });
        }
        _host.Publish();
    }

    private Element WithToast(string key, Element page, AppStyle style)
    {
        var toast = NativeMessages.LatestToast(_state.Notices) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast(key, toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, page);
    }

    private Element? Notices(AppStyle style) =>
        ActivityParts.Banners(NativeDiaryAccess.Notices, NativeDiaryAccess.Notice,
            NativeMessages.Banners(_state.Notices), style, () => Fire(_presenter.DismissNoticesAsync),
            NativeDiaryAccess.DismissNotices, Text(NativeDiaryText.Dismiss));

    // ---- List (activity page) ----

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        if (state.Page == NativeDiaryPage.List && Notices(style) is { } notices)
            items.Add(notices);
        var list = state.List;
        if (state.Phase is NativePhase.Blocked or NativePhase.Error)
        {
            items.Add(style.InlineMessage(NativeDiaryAccess.Error, Text(state.ErrorKey ?? NativeDiaryText.Unavailable),
                NativeMessageKind.Error, Text));
            items.Add(style.Button(NativeDiaryAccess.GoBack, Text(NativeDiaryText.GoBack), _host.Exit,
                AppButtonRole.Secondary));
        }
        else if (state.Phase is NativePhase.Idle or NativePhase.Loading || list is null || list.IsLoading)
        {
            var wide = ActivityWait.PageWidth(style);
            items.Add(_wait.Said(NativeDiaryAccess.Loading, Text("Common_Loading"), style));
            items.Add(_wait.Block(NativeDiaryAccess.Loading + ".today", wide, 140));
            items.Add(_wait.Bar(NativeDiaryAccess.Loading + ".past", 0.4, 24, wide));
            for (var entry = 0; entry < 3; entry++)
                items.Add(_wait.Block($"{NativeDiaryAccess.Loading}.entry.{entry}", wide, 64));
        }
        else
        {
            items.Add(TodayCard(list, style));
            if (!list.PastEntries.IsDefaultOrEmpty)
            {
                items.Add(style.Text(NativeDiaryAccess.PastEntries + ".title", Text(NativeDiaryText.PastEntries),
                    TextRole.Title2, heading: true));
                items.Add(new Surface(NativeDiaryAccess.PastEntries)
                {
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    Children = [.. list.PastEntries.Select(entry => EntryCard(entry, style))],
                });
            }
            else if (list.Today is null)
                items.Add(new Surface(NativeDiaryAccess.Empty)
                {
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "center",
                    FrameAlignment = "center",
                    PaddingTop = 24,
                    PaddingBottom = 24,
                    PaddingLeading = 24,
                    PaddingTrailing = 24,
                    Children =
                    [
                        SourceIcon(NativeDiaryAccess.Empty + ".icon", "book.closed", AppColors.Secondary),
                        style.Text(NativeDiaryAccess.Empty + ".text", Text(NativeDiaryText.EmptyState),
                            TextRole.Body2, AppTextTone.Secondary),
                    ],
                });
        }
        var page = ActivityParts.Page(NativeDiaryAccess.List, "native.diary.list.content",
            Text(NativeDiaryText.Title), items, style);
        return WithToast("native.diary.list.toast", page, style);
    }

    // Source LabelButton: a symbol beside a title gets the button font size
    // (SourceUiStyle.SizeGlyphsBesideTitle, which the default scale matches); a symbol alone
    // is a plain Views.Image, drawn large (DiaryScreen.cs:362-364,416,426,450-451).
    private static string IconOnlyScale(bool titled) => titled ? string.Empty : AppStyle.SourceImageScale;

    // Source DiaryScreen draws every symbol as a plain Views.Image, which the old shim scales
    // large at the body font (SwiftUINode.swift:2082-2090).
    private static AppSymbol SourceIcon(string key, string name, ColorPair? role = null) =>
        AppStyle.Glyph(key, name, role, imageScale: AppStyle.SourceImageScale);

    private ActionButton TodayCard(NativeDiaryListState list, AppStyle style)
    {
        var title = Text(list.Today is null ? NativeDiaryText.StartToday : NativeDiaryText.ContinueToday);
        var detail = list.Today is null ? Text(NativeDiaryText.StartTodayHint)
            : string.Format(CultureInfo.CurrentCulture, Text(NativeDiaryText.WordCount), list.Today.WordCount);
        return new ActionButton(NativeDiaryAccess.Today)
        {
            Style = "plain",
            FlexibleWidth = true,
            AccessibilityText = $"{title}. {detail}",
            Action = () => Fire(_presenter.OpenTodayAsync),
            Children =
            [
                style.Card(NativeDiaryAccess.Today + ".card",
                [
                    new Surface(NativeDiaryAccess.Today + ".row")
                    {
                        Axis = "horizontal",
                        Spacing = 16,
                        FlexibleWidth = true,
                        Alignment = "center",
                        Children =
                        [
                            SourceIcon(NativeDiaryAccess.Today + ".icon", "square.and.pencil"),
                            new Surface(NativeDiaryAccess.Today + ".labels")
                            {
                                Spacing = 2,
                                FlexibleWidth = true,
                                Alignment = "leading",
                                FrameAlignment = "leading",
                                Children =
                                [
                                    style.Text(NativeDiaryAccess.Today + ".title", title, TextRole.Body1Strong),
                                    style.Text(NativeDiaryAccess.TodayWordCount, detail, TextRole.Small,
                                        AppTextTone.Secondary),
                                ],
                            },
                            SourceIcon(NativeDiaryAccess.Today + ".chevron", "chevron.right", AppColors.Secondary),
                        ],
                    },
                ]),
            ],
        };
    }

    private ActionButton EntryCard(NativeDiaryEntrySummary entry, AppStyle style)
    {
        var id = entry.AccessibilityId;
        var date = entry.DateKey is null ? NativeDiaryText.FormatDate(entry.EntryDate) : Text(entry.DateKey);
        var left = new List<Element> { style.Text($"{id}.date", date, TextRole.Body1Strong) };
        if (!string.IsNullOrWhiteSpace(entry.Snippet))
            left.Add(style.Text($"{id}.snippet", entry.Snippet, TextRole.Small, AppTextTone.Secondary,
                lineLimit: 1));
        var words = string.Format(CultureInfo.CurrentCulture, Text(NativeDiaryText.WordCount), entry.WordCount);
        var surface = style.Appearance.ListRowSurface;
        var right = new List<Element>
        {
            new Surface($"{id}.word-count")
            {
                PaddingTop = 2,
                PaddingBottom = 2,
                PaddingLeading = 8,
                PaddingTrailing = 8,
                CornerRadius = 8,
                FillLight = surface.Light,
                FillDark = surface.Dark,
                Children = [style.Text($"{id}.word-count.text", words, TextRole.BadgeSmall,
                    AppTextTone.Secondary)],
            },
        };
        if (entry.HasFeedback)
            right.Add(new AppSymbol($"{id}.feedback")
            {
                Name = "sparkles",
                ColorLight = AppColors.PrimaryText.Light,
                ColorDark = AppColors.PrimaryText.Dark,
                ImageScale = AppStyle.SourceImageScale,
                AccessibilityText = Text(NativeDiaryText.HasFeedback),
            });
        var label = entry.HasFeedback ? $"{date}. {words}. {Text(NativeDiaryText.HasFeedback)}" : $"{date}. {words}";
        return new ActionButton(id)
        {
            Style = "plain",
            FlexibleWidth = true,
            AccessibilityText = label,
            Action = () => Fire(token => _presenter.OpenEntryAsync(entry.Id, token)),
            Children =
            [
                style.Card(id + ".card",
                [
                    new Surface(id + ".row")
                    {
                        Axis = "horizontal",
                        Spacing = 16,
                        FlexibleWidth = true,
                        Alignment = "center",
                        Children =
                        [
                            new Surface(id + ".left")
                            {
                                Spacing = 4,
                                FlexibleWidth = true,
                                Alignment = "leading",
                                FrameAlignment = "leading",
                                Children = [.. left],
                            },
                            new Surface(id + ".right") { Spacing = 4, Alignment = "center", Children = [.. right] },
                        ],
                    },
                ]),
            ],
        };
    }

    // ---- Child page: editor or viewer ----

    private string ChildTitle => _state.Page == NativeDiaryPage.Viewer
        && _state.Viewer is { IsLoading: false, NotFound: false } viewer
            ? NativeDiaryText.FormatDate(viewer.EntryDate)
            : Text(_state.Page == NativeDiaryPage.Editor ? NativeDiaryText.TodayTitle : NativeDiaryText.Title);

    private Element RenderChild()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        Element? bar = null;
        string scrollKey, contentKey;
        var insetIdentifier = string.Empty;
        if (state.Page == NativeDiaryPage.Editor && state.Editor is { IsLoading: false } editor)
        {
            // Source: the body and the editor bar together carry the editor identifier
            // (DiaryScreen.cs:289-293).
            scrollKey = "native.diary.editor.scroll";
            contentKey = "native.diary.editor.body";
            insetIdentifier = NativeDiaryAccess.Editor;
            // The released editor keeps an empty notices slot in its 12 pt stack.
            items.Add(new Surface("native.diary.editor.notices")
            {
                FlexibleWidth = true,
                Children = Notices(style) is { } notices ? [notices] : [],
            });
            items.Add(PromptCard(editor, style));
            items.Add(EditorField(editor, style));
            bar = InputBar(editor, style);
        }
        else if (state.Page == NativeDiaryPage.Viewer && state.Viewer is { IsLoading: false } viewer)
        {
            // Source: the scroll carries the viewer identifier (DiaryScreen.cs:532-533).
            scrollKey = NativeDiaryAccess.Viewer;
            contentKey = "native.diary.viewer.content-stack";
            items.AddRange(Viewer(viewer, style));
        }
        else
        {
            contentKey = "native.diary.child.content";
            scrollKey = contentKey + ".scroll";
        {
            items.Add(_wait.Said(NativeDiaryAccess.Loading, Text("Common_Loading"), style));
            items.AddRange(_wait.Lines(NativeDiaryAccess.Loading + ".line", 6, 22 * style.TextScale, ActivityWait.PageWidth(style)));
        }
        }
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        var scroll = new Scroll(scrollKey)
        {
            Title = ChildTitle,
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            ScrollDismissesKeyboard = "interactively",
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface(contentKey)
                {
                    // Source editor body spacing 12 and padding 16/8; the viewer uses the page gap.
                    Spacing = bar is null ? LayoutMetrics.PageGap : 12,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    PaddingTop = 16,
                    PaddingBottom = bar is null ? 16 : 8,
                    PaddingLeading = gutter,
                    PaddingTrailing = gutter,
                    Children = [.. items],
                },
            ],
        };
        // The root stays the same BottomInset on every path; only the editor adds its bar.
        Element inset = new AppBottomInset("native.diary.child.inset")
        {
            Identifier = insetIdentifier,
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = bar is null ? [scroll] : [scroll, bar],
        };
        // Every path takes the tap, so the tree shape stays the same; the bar is outside the field too.
        return WithToast("native.diary.child.toast", ActivityParts.ClearsFocus(inset, () => ChangeEditorFocus(false)), style);
    }

    // The editor reports its focus; a change draws the page again, so a later clear reaches it.
    private void ChangeEditorFocus(bool focused)
    {
        if (_editorFocused == focused)
            return;
        _editorFocused = focused;
        RenderChildPage("focus");
    }

    private TextEditor EditorField(NativeDiaryEditorState editor, AppStyle style)
    {
        var placeholder = Text(NativeDiaryText.EditorPlaceholder);
        return new TextEditor(NativeDiaryAccess.Input)
        {
            LineHeight = AppStyle.InputLineHeight,
            AccessibilityText = placeholder,
            Placeholder = placeholder,
            Value = editor.Content,
            MinHeight = 160,
            HidesBackground = true,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            Focused = _editorFocused,
            FocusChanged = ChangeEditorFocus,
            Changed = OnContentChanged,
        }.Font(AppFont.Face(style.Appearance.FontPostScriptName(400) ?? string.Empty,
            editor.FontSize * style.TextScale, 400));
    }

    // Typing stores the text. The page is drawn again only when the bar changes (the word count,
    // the stars or the save status), so most keys do not replace a Hangul composition.
    private void OnContentChanged(string value)
    {
        var before = _state.Editor;
        if (_presenter.SetContent(value) is not { } editor)
            return;
        _state = _state with { Editor = editor };
        if (before is null || before.WordCount != editor.WordCount || before.SaveStatus != editor.SaveStatus)
            _host.Publish();
    }

    private Surface PromptCard(NativeDiaryEditorState editor, AppStyle style)
    {
        var collapsed = editor.IsPromptCollapsed;
        var toggleLabel = new List<Element>
        {
            SourceIcon(NativeDiaryAccess.PromptToggle + ".chevron", collapsed ? "chevron.right" : "chevron.down",
                AppColors.Secondary),
            style.Text(NativeDiaryAccess.PromptToggle + ".text",
                Text(NativeDiaryText.Prompt).ToUpper(CultureInfo.CurrentCulture), TextRole.Small,
                AppTextTone.Secondary),
        };
        if (collapsed && !string.IsNullOrWhiteSpace(editor.PromptText))
            toggleLabel.Add(new Surface(NativeDiaryAccess.PromptToggle + ".preview")
            {
                Opacity = 0.75,
                Children = [style.Text(NativeDiaryAccess.PromptToggle + ".preview.text", editor.PromptText,
                    TextRole.Small, AppTextTone.Secondary, lineLimit: 1)],
            });
        var header = new List<Element>
        {
            new ActionButton(NativeDiaryAccess.PromptToggle)
            {
                Style = "plain",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                AccessibilityText = Text(NativeDiaryText.TogglePrompt),
                AccessibilitySelected = !collapsed,
                Action = () => Fire(_presenter.TogglePromptCollapsedAsync),
                Children =
                [
                    new Surface(NativeDiaryAccess.PromptToggle + ".row")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Alignment = "center",
                        Children = [.. toggleLabel],
                    },
                ],
            },
        };
        if (!collapsed)
        {
            var wide = style.ViewportWidth >= 768;
            var label = Text(NativeDiaryText.NewPrompt);
            // Waits for Next runtime: a spinner inside a button label (source IndeterminateProgress
            // in the New prompt button, Features/Activities/DiaryScreen.cs:358-359). The button
            // shows its disabled state while the prompt loads.
            header.Add(style.Button(NativeDiaryAccess.NewPrompt, wide ? label : string.Empty,
                () => Fire(_presenter.RefreshPromptAsync), AppButtonRole.Secondary, !editor.IsLoadingPrompt,
                symbol: "arrow.clockwise", accessibilityText: label, customAvailability: true,
                horizontalPadding: 10, imageScale: IconOnlyScale(wide)));
        }
        var rows = new List<Element>
        {
            new Surface(NativeDiaryAccess.PromptCard + ".header")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children = [.. header],
            },
        };
        if (!collapsed)
        {
            if (!string.IsNullOrWhiteSpace(editor.PromptText))
            {
                rows.Add(style.Text(NativeDiaryAccess.PromptText, editor.PromptText, TextRole.Body1));
                if (!string.IsNullOrWhiteSpace(editor.PromptHint))
                    rows.Add(style.Text(NativeDiaryAccess.PromptHint, editor.PromptHint, TextRole.Small,
                        AppTextTone.Secondary));
            }
            else
                rows.Add(style.Text(NativeDiaryAccess.PromptEmpty, Text(NativeDiaryText.NoPromptYet),
                    TextRole.Body2, AppTextTone.Secondary));
        }
        return style.Card(NativeDiaryAccess.PromptCard, [.. rows], spacing: 4);
    }

    private Surface InputBar(NativeDiaryEditorState editor, AppStyle style)
    {
        var stars = Enumerable.Range(1, 3).Select(index => (Element)SourceIcon(
            $"{NativeDiaryAccess.Stars}.{index}", index <= editor.Stars ? "star.fill" : "star",
            index <= editor.Stars ? AppColors.Warning : AppColors.Secondary)).ToArray();
        var starRow = new Surface(NativeDiaryAccess.Stars)
        {
            Axis = "horizontal",
            Spacing = 2,
            AccessibilityText =
                $"{string.Format(CultureInfo.CurrentCulture, Text(NativeDiaryText.StarsLabel), editor.Stars)}. {Text(NativeDiaryText.StarsTooltip)}",
            Children = stars,
        };
        var count = style.Text(NativeDiaryAccess.WordCount, string.Format(CultureInfo.CurrentCulture,
            Text(NativeDiaryText.Stars), editor.WordCount), TextRole.Body2, AppTextTone.Secondary, lineLimit: 1);
        var left = new Surface("native.diary.bar.left")
        {
            Axis = "horizontal",
            Spacing = 8,
            Alignment = "center",
            Children = [starRow, count],
        };
        var right = new List<Element>
        {
            style.Button(NativeDiaryAccess.FontDecrease, string.Empty, () => Fire(_presenter.DecreaseFontSizeAsync),
                AppButtonRole.Secondary, editor.CanDecreaseFont, symbol: "minus",
                accessibilityText: Text(NativeDiaryText.DecreaseFontSize), customAvailability: true,
                horizontalPadding: 10, imageScale: IconOnlyScale(false)),
            style.Text(NativeDiaryAccess.FontSize, $"{editor.FontSize}px", TextRole.Small,
                accessibilityText: $"{Text("Reading_FontSize")} {editor.FontSize}"),
            style.Button(NativeDiaryAccess.FontIncrease, string.Empty, () => Fire(_presenter.IncreaseFontSizeAsync),
                AppButtonRole.Secondary, editor.CanIncreaseFont, symbol: "plus",
                accessibilityText: Text(NativeDiaryText.IncreaseFontSize), customAvailability: true,
                horizontalPadding: 10, imageScale: IconOnlyScale(false)),
        };
        var wide = style.ViewportWidth >= 600;
        var status = new List<Element>();
        if (editor.SaveStatus == NativeDiarySaveStatus.Saving)
            status.Add(new Surface(NativeDiaryAccess.SaveStatus)
            {
                Axis = "horizontal",
                Spacing = 4,
                Alignment = "center",
                Children =
                [
                    new Progress(NativeDiaryAccess.SaveStatus + ".progress")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeDiaryText.Saving),
                    },
                    style.Text(NativeDiaryAccess.SaveStatus + ".text", Text(NativeDiaryText.Saving),
                        TextRole.Small, AppTextTone.Secondary),
                ],
            });
        else if (editor.SaveStatus == NativeDiarySaveStatus.Saved)
            status.Add(new Surface(NativeDiaryAccess.SaveStatus)
            {
                Axis = "horizontal",
                Spacing = 4,
                Alignment = "center",
                AccessibilityText = Text(NativeDiaryText.Saved),
                Children =
                [
                    SourceIcon(NativeDiaryAccess.SaveStatus + ".icon", "checkmark.circle", AppColors.Success),
                    style.Text(NativeDiaryAccess.SaveStatus + ".text", Text(NativeDiaryText.Saved),
                        TextRole.Small, AppTextTone.Success),
                ],
            });
        var saveLabel = Text(NativeDiaryText.Save);
        var saveTitled = style.ViewportWidth >= 768;
        var save = style.Button(NativeDiaryAccess.Save, saveTitled ? saveLabel : string.Empty,
            () => Fire(token => _presenter.SaveAsync(false, token)), enabled: editor.CanSave,
            symbol: "square.and.arrow.down", accessibilityText: saveLabel, customAvailability: true,
            horizontalPadding: 12, imageScale: IconOnlyScale(saveTitled));
        Element[] trailing = wide ? [.. right, .. status, save] : [.. status, .. right, save];
        var trailingRow = new Surface("native.diary.bar.right")
        {
            Axis = "horizontal",
            Spacing = 8,
            Alignment = "center",
            FlexibleWidth = !wide,
            FrameAlignment = "trailing",
            Children = trailing,
        };
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        // Source flex-wrap: the two groups share a row from 600 pt, otherwise they stack.
        return new Surface("native.diary.bar")
        {
            Axis = wide ? "horizontal" : "vertical",
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = wide ? "center" : "leading",
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = style.Appearance.BodyBackground.Light,
            FillDark = style.Appearance.BodyBackground.Dark,
            Children = wide
                ? [left, new Surface("native.diary.bar.spacer") { FlexibleWidth = true }, trailingRow]
                : [left, trailingRow],
        };
    }

    private IEnumerable<Element> Viewer(NativeDiaryViewerState viewer, AppStyle style)
    {
        if (Notices(style) is { } notices)
            yield return notices;
        if (viewer.NotFound)
        {
            yield return new Surface(NativeDiaryAccess.NotFound)
            {
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                FrameAlignment = "center",
                PaddingTop = 24,
                PaddingBottom = 24,
                PaddingLeading = 24,
                PaddingTrailing = 24,
                Children =
                [
                    SourceIcon(NativeDiaryAccess.NotFound + ".icon", "exclamationmark.triangle", AppColors.Warning),
                    style.Text(NativeDiaryAccess.NotFound + ".text", Text(NativeDiaryText.NotFound),
                        TextRole.Body1, AppTextTone.Secondary),
                    style.Button(NativeDiaryAccess.GoBack, Text(NativeDiaryText.GoBack),
                        () => Fire(_presenter.BackToListAsync), AppButtonRole.Secondary),
                ],
            };
            yield break;
        }
        if (!string.IsNullOrWhiteSpace(viewer.PromptText))
        {
            var prompt = new List<Element>
            {
                style.Text(NativeDiaryAccess.ViewerPrompt + ".label",
                    Text(NativeDiaryText.Prompt).ToUpper(CultureInfo.CurrentCulture), TextRole.Small,
                    AppTextTone.Secondary),
                style.Text(NativeDiaryAccess.ViewerPrompt + ".text", viewer.PromptText, TextRole.Body1),
            };
            if (!string.IsNullOrWhiteSpace(viewer.PromptHint))
                prompt.Add(style.Text(NativeDiaryAccess.ViewerPrompt + ".hint", viewer.PromptHint,
                    TextRole.Small, AppTextTone.Secondary));
            yield return style.Card(NativeDiaryAccess.ViewerPrompt, [.. prompt], spacing: 4);
        }
        yield return style.Card("native.diary.viewer.card",
        [
            new Surface("native.diary.viewer.meta")
            {
                Axis = "horizontal",
                FlexibleWidth = true,
                Children =
                [
                    style.Text(NativeDiaryAccess.ViewerDate, NativeDiaryText.FormatDate(viewer.EntryDate),
                        TextRole.Small, AppTextTone.Secondary),
                    new Surface("native.diary.viewer.meta.spacer") { FlexibleWidth = true },
                    style.Text(NativeDiaryAccess.ViewerWordCount, string.Format(CultureInfo.CurrentCulture,
                        Text(NativeDiaryText.WordCount), viewer.WordCount), TextRole.Small,
                        AppTextTone.Secondary),
                ],
            },
            style.Text(NativeDiaryAccess.ViewerContent, viewer.Content, TextRole.Body1),
        ]);
        yield return FeedbackCard(viewer, style);
    }

    private Surface FeedbackCard(NativeDiaryViewerState viewer, AppStyle style)
    {
        var buttonText = viewer.IsLoadingFeedback ? Text(NativeDiaryText.Analyzing)
            : Text(viewer.HasFeedback ? NativeDiaryText.Regenerate : NativeDiaryText.GetFeedback);
        // Waits for Next runtime: a spinner inside a button label (source IndeterminateProgress in
        // the feedback button while it analyzes, Features/Activities/DiaryScreen.cs:567-568). The
        // button shows "Analyzing" disabled, with its arrow.
        var rows = new List<Element>
        {
            new Surface(NativeDiaryAccess.Feedback + ".header")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children =
                [
                    new Surface(NativeDiaryAccess.Feedback + ".title")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Alignment = "center",
                        Children =
                        [
                            SourceIcon(NativeDiaryAccess.Feedback + ".icon", "sparkles"),
                            style.Text(NativeDiaryAccess.Feedback + ".title.text", Text(NativeDiaryText.AiFeedback),
                                TextRole.Title3, heading: true),
                        ],
                    },
                    style.Button(NativeDiaryAccess.FeedbackButton, buttonText,
                        () => Fire(_presenter.RequestFeedbackAsync), AppButtonRole.Secondary,
                        !viewer.IsLoadingFeedback, symbol: "arrow.clockwise", customAvailability: true,
                        horizontalPadding: 12),
                ],
            },
        };
        if (viewer.HasFeedback)
        {
            void Section(string key, string? value, TextRole role, string id)
            {
                if (string.IsNullOrWhiteSpace(value))
                    return;
                rows.Add(new Surface(id)
                {
                    Spacing = 2,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    Children =
                    [
                        style.Text(id + ".label", Text(key).ToUpper(CultureInfo.CurrentCulture), TextRole.Small,
                            AppTextTone.Secondary),
                        style.Text(id + ".text", value, role),
                    ],
                });
            }
            Section(NativeDiaryText.Recommended, viewer.FeedbackRecommended, TextRole.Body1,
                NativeDiaryAccess.FeedbackRecommended);
            Section(NativeDiaryText.Notes, viewer.FeedbackNotes, TextRole.Body2, NativeDiaryAccess.FeedbackNotes);
            Section(NativeDiaryText.Strengths, viewer.FeedbackStrengths, TextRole.Body2,
                NativeDiaryAccess.FeedbackStrengths);
        }
        else if (!viewer.IsLoadingFeedback)
            rows.Add(style.Text(NativeDiaryAccess.FeedbackHint, Text(NativeDiaryText.FeedbackHint), TextRole.Body2,
                AppTextTone.Secondary));
        return style.Card(NativeDiaryAccess.Feedback, [.. rows], spacing: 12);
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }

    /// <summary>The editor or viewer page on the Study stack, drawn from the Diary's state.</summary>
    private sealed class DiaryChildPage(DiaryComponent owner) : Component
    {
        internal bool IsMounted { get; private set; }

        protected override Element Body()
        {
            IsMounted = true;
            return owner.RenderChild();
        }
    }
}
