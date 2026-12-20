using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// Source ConversationScreen: toolbar scenario and language menus; persona and learner bubbles with
// corrections, comprehension and Listen; the reply indicator; the Playing audio / Stop bar. The
// composer follows Messages: a round quick-phrases button before a capsule field, Return sends,
// and the waveform button in the field starts voice mode. In voice mode a panel (status, input
// level, the pace menu, End) takes the composer's place.
internal sealed class ConversationComponent : Component, IActivityPage
{
    private const double ComposerHeight = 40;
    private readonly ActivityHost _host;
    private readonly NativeConversationPresenter _presenter;
    private NativeConversationState _state = new(NativePhase.Loading, IsStarting: true);
    private string _typed = string.Empty;
    private int _typedVersion = -1;
    private int _chatKey;
    private long _scrollVersion;
    private long _toastClosedId;

    internal ConversationComponent(ActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeConversationPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeConversationText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeConversationState state)
    {
        _state = state;
        _host.Publish();
    }

    // Commands bypass the controller's busy gate so a slow reply never disables Back; the
    // presenter serializes them.
    private void Fire(Func<CancellationToken, Task<NativeConversationState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeConversationState>> action)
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
            _host.Logger?.LogError(ex, "Next Conversation action failed.");
            _state = _state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] };
        }
        _host.Publish();
    }

    /// <summary>Changes when anything a bubble shows changes; the mic level alone leaves it alone.</summary>
    internal static int ChatKey(NativeConversationState state)
    {
        var hash = new HashCode();
        hash.Add(state.IsWaitingForReply);
        foreach (var message in state.Messages.IsDefault ? [] : state.Messages)
        {
            hash.Add(message.Index);
            hash.Add(message.IsUser);
            hash.Add(message.Text);
            hash.Add(message.IsVoice);
            hash.Add(message.IsTranscribing);
            hash.Add(message.Comprehension);
            hash.Add(message.Corrections.IsDefault ? 0 : message.Corrections.Length);
            hash.Add(message.ToolNotes.IsDefault ? 0 : message.ToolNotes.Length);
        }
        return hash.ToHashCode();
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        var ready = state.Phase == NativePhase.Ready && state.Destination == NativeDestination.Activity;
        var chatKey = ChatKey(state);
        if (chatKey != _chatKey)
        {
            _chatKey = chatKey;
            _scrollVersion++;
        }
        var rows = new List<Element>();
        Element? footer = null;
        if (state.Phase is NativePhase.Idle or NativePhase.Loading)
        {
            var starting = Text(NativeConversationText.Starting);
            rows.Add(new Surface("native.conversation.loading.frame")
            {
                Spacing = 16,
                FlexibleWidth = true,
                Alignment = "center",
                FrameAlignment = "center",
                PaddingTop = 32,
                Children =
                [
                    new Progress(NativeConversationAccess.Loading) { Title = string.Empty, AccessibilityText = starting },
                    style.Text("native.conversation.loading.text", starting, TextRole.Body1,
                        AppTextTone.Secondary),
                ],
            });
        }
        else if (ready)
        {
            if (ActivityParts.Banners(NativeConversationAccess.Notices, NativeConversationAccess.Notice,
                    NativeMessages.Banners(state.Notices), style, () => Fire(_presenter.DismissNoticesAsync),
                    NativeConversationAccess.DismissNotices, Text(NativeConversationText.Dismiss)) is { } notices)
                rows.Add(notices);
            rows.AddRange(ChatRows(state, style));
            footer = Footer(state, style, gutter);
        }
        else
        {
            rows.Add(style.InlineMessage(NativeConversationAccess.Blocked,
                Text(state.ErrorKey ?? NativeConversationText.Unavailable), NativeMessageKind.Error, Text));
            rows.Add(style.Button(NativeConversationAccess.BlockedBack, Text(NativeConversationText.GoBack),
                _host.Exit, AppButtonRole.Secondary));
        }
        var stream = new Surface(NativeConversationAccess.Messages)
        {
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "leading",
            FrameAlignment = "leading",
            // The released page puts notices in a top stack (8 above) over the chat stack (8 above),
            // so an empty top stack still adds 8.
            PaddingTop = ready && !state.Notices.IsDefaultOrEmpty ? 8 : 16,
            PaddingBottom = 8,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            Children = [.. rows],
        };
        var scroll = new Scroll(NativeConversationAccess.Screen)
        {
            Title = Text(NativeConversationText.Title),
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            // Source Scroll.anchoredToBottom: the newest message (or the reply indicator) stays in view.
            ScrollTarget = ready && rows.Count > 0 ? rows[^1].Key : string.Empty,
            ScrollAnchor = "bottom",
            ScrollRequest = _scrollVersion,
            ScrollAnimated = true,
            ScrollDismissesKeyboard = "interactively",
            Children = [stream],
        };
        var inset = new AppBottomInset("native.conversation.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = footer is null ? [scroll] : [scroll, footer],
        };
        // The root stays the same Toolbar on every path; the menus are its items.
        var toolbar = new List<Element> { inset };
        if (state.Phase != NativePhase.Blocked && state.Destination == NativeDestination.Activity)
        {
            if (ready && !state.Scenarios.IsDefaultOrEmpty)
                toolbar.Add(new ToolbarItem(NativeConversationAccess.Scenario + ".item")
                {
                    Placement = "primaryAction",
                    Children = [ScenarioMenu(state)],
                });
            toolbar.Add(new ToolbarItem(NativeConversationAccess.Language + ".item")
            {
                Placement = "primaryAction",
                Children = [LanguageMenu(state, style)],
            });
            toolbar.Add(new ToolbarItem(NativeConversationAccess.History + ".item")
            {
                Placement = "primaryAction",
                Children = [new ActionButton(NativeConversationAccess.History)
                {
                    Title = Text(NativeConversationText.History),
                    Symbol = "clock.arrow.circlepath",
                    AccessibilityText = Text(NativeConversationText.History),
                    IsEnabled = state.CanOpenHistory,
                    Action = () => Fire(_presenter.OpenHistoryAsync),
                }],
            });
        }
        Element page = HistorySheet(state, new Toolbar("native.conversation.toolbar") { Children = [.. toolbar] });
        var toast = NativeMessages.LatestToast(state.Notices) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.conversation.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, page);
    }

    // ---- Earlier conversations ----

    /// <summary>
    /// The earlier conversations in the chat's language, in a sheet over the chat: tap one to
    /// continue it, swipe it to delete it (asked first). A swipe down closes the sheet.
    /// </summary>
    private Sheet HistorySheet(NativeConversationState state, Element page) => new(NativeConversationAccess.History + ".sheet")
    {
        Destination = state.History is { } history ? HistoryList(history) : null,
        Detents = "medium,large",
        DragIndicator = "visible",
        Dismissed = reason =>
        {
            if (!DismissReason.ByApp(reason))
            {
                _pendingDelete = null;
                Fire(_presenter.CloseHistoryAsync);
            }
        },
        Children = [page],
    };

    private NativeConversationHistoryItem? _pendingDelete;

    private Element HistoryList(NativeConversationHistory history)
    {
        var rows = new List<Element>();
        if (history.ErrorKey is { } error)
            rows.Add(new Caption(NativeConversationAccess.HistoryError) { Value = Text(error) });
        if (history.IsLoading)
            rows.Add(new Progress(NativeConversationAccess.HistoryLoading)
            {
                Title = string.Empty,
                AccessibilityText = Text(NativeConversationText.History),
            });
        else if (history.Items.IsDefaultOrEmpty)
            rows.Add(new Caption(NativeConversationAccess.HistoryEmpty) { Value = Text(NativeConversationText.HistoryEmpty) });
        else
            rows.AddRange(history.Items.Select(HistoryRow));
        var list = new Microsoft.SwiftUI.Elements.List(NativeConversationAccess.HistoryList)
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Children = [new Section(NativeConversationAccess.HistoryList + ".section") { Children = [.. rows] }],
        }.NavigationTitle(Text(NativeConversationText.History));
        var pending = _pendingDelete;
        var confirm = new Alert(NativeConversationAccess.HistoryDeleteConfirm + ".dialog")
        {
            Title = Text(NativeConversationText.DeleteConfirm),
            Message = pending?.Name(Text) ?? string.Empty,
            IsPresented = pending is not null,
            Actions =
            [
                new DialogAction { Identifier = "cancel", Title = Text(NativeConversationText.Cancel) },
                new DialogAction { Identifier = "confirm", Title = Text(NativeConversationText.Delete) },
            ],
            Selected = choice =>
            {
                _pendingDelete = null;
                if (choice == "confirm" && pending is not null)
                    Fire(token => _presenter.DeleteHistoryAsync(pending.Id, token));
                else
                    _host.Publish();
            },
            Dismissed = _ =>
            {
                if (_pendingDelete is null)
                    return;
                _pendingDelete = null;
                _host.Publish();
            },
            Children = [list],
        };
        return new NavigationStack(NativeConversationAccess.History + ".stack")
        {
            Children = [new Toolbar(NativeConversationAccess.History + ".toolbar")
            {
                Children =
                [
                    confirm,
                    new ToolbarItem(NativeConversationAccess.HistoryDone + ".item")
                    {
                        Placement = "confirmationAction",
                        Children = [new ActionButton(NativeConversationAccess.HistoryDone)
                        {
                            Title = Text(NativeConversationText.Done),
                            Action = () => Fire(_presenter.CloseHistoryAsync),
                        }],
                    },
                ],
            }],
        };
    }

    private Element HistoryRow(NativeConversationHistoryItem item)
    {
        var style = _host.Style();
        var id = item.AccessibilityId;
        var name = item.Name(Text);
        var detail = item.Detail(Text, TimeZoneInfo.Local);
        Element row = new Button(id)
        {
            AccessibilityText = item.IsCurrent ? $"{name}, {detail}, {item.Preview}"
                : $"{string.Format(CultureInfo.CurrentCulture, Text(NativeConversationText.ResumeNamed), name)}, {detail}, {item.Preview}",
            Action = () =>
            {
                if (!item.IsCurrent)
                    Fire(token => _presenter.ResumeAsync(item.Id, token));
            },
            Children = [new Surface(id + ".label")
            {
                Alignment = "leading",
                Spacing = 2,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    style.Text(id + ".title", name, TextRole.ListTitle, lineLimit: 1),
                    style.Text(id + ".detail", detail, TextRole.Small, AppTextTone.Secondary, lineLimit: 1),
                    style.Text(id + ".preview", item.Preview, TextRole.Body2, AppTextTone.Secondary, lineLimit: 2),
                ],
            }],
        };
        return row.SwipeActions(HorizontalEdge.Trailing, false,
            AppSwipe.Action(item.DeleteId, Text(NativeConversationText.Delete), "trash",
                AppColors.DangerFill.Light, AppColors.DangerFill.Dark,
                () =>
                {
                    _pendingDelete = item;
                    _host.Publish();
                },
                accessibilityText: string.Format(CultureInfo.CurrentCulture, Text(NativeConversationText.DeleteNamed), name)));
    }

    // ---- Toolbar menus ----

    // Source: a toolbar menu instead of the web picker above the chat. Titled, so a toolbar out of
    // room lists it in its "More" menu (issue #218).
    private Menu ScenarioMenu(NativeConversationState state)
    {
        var selected = state.ActiveScenarioId ?? state.Scenarios[0].Id;
        var name = state.Scenarios.FirstOrDefault(item => item.Id == selected)?.DisplayName ?? string.Empty;
        return new Menu(NativeConversationAccess.Scenario)
        {
            Title = Text(NativeConversationText.Scenario),
            Symbol = "theatermasks",
            IconOnly = true,
            AccessibilityText = $"{Text(NativeConversationText.Scenario)}, {name}",
            Children =
            [
                .. state.Scenarios.Select(item =>
                {
                    var id = item.Id;
                    return Choice($"{NativeConversationAccess.Scenario}.{id}", item.DisplayName, id == selected,
                        token => _presenter.SelectScenarioAsync(id, token));
                }),
            ],
        };
    }

    private Menu LanguageMenu(NativeConversationState state, AppStyle style)
    {
        // Source: the translate icon, with the language name from md widths up.
        var wide = style.ViewportWidth >= 768;
        return new Menu(NativeConversationAccess.Language)
        {
            Title = wide ? state.TargetLanguage : Text(NativeConversationText.ChangeLanguage),
            Symbol = "translate",
            IconOnly = !wide,
            AccessibilityText = $"{Text(NativeConversationText.ChangeLanguage)}, {state.TargetLanguage}",
            Children =
            [
                .. NativeConversationState.Languages.Select(language => Choice(
                    $"{NativeConversationAccess.LanguageOption}.{language}", language,
                    language == state.TargetLanguage, token => _presenter.SelectLanguageAsync(language, token))),
            ],
        };
    }

    /// <summary>A menu choice; the current one has a checkmark.</summary>
    private ActionButton Choice(string id, string title, bool active,
        Func<CancellationToken, Task<NativeConversationState>> action) => new(id)
    {
        Title = title,
        Symbol = active ? "checkmark" : string.Empty,
        AccessibilitySelected = active,
        Action = () => Fire(action),
    };

    // ---- Chat ----

    private IEnumerable<Element> ChatRows(NativeConversationState state, AppStyle style)
    {
        foreach (var message in state.Messages.IsDefault ? [] : state.Messages)
            yield return Bubble(message, style);
        if (state.IsWaitingForReply)
            yield return new Surface(NativeConversationAccess.Typing + ".row")
            {
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    new Surface(NativeConversationAccess.Typing)
                    {
                        PaddingTop = 12,
                        PaddingBottom = 12,
                        PaddingLeading = 16,
                        PaddingTrailing = 16,
                        CornerRadius = 16,
                        FillLight = AppColors.Card.Light,
                        FillDark = AppColors.Card.Dark,
                        Children = [new Progress(NativeConversationAccess.Typing + ".progress")
                        {
                            Title = string.Empty,
                            AccessibilityText = Text("Common_Loading"),
                        }],
                    },
                ],
            };
    }

    private Surface Bubble(NativeConversationMessage message, AppStyle style)
    {
        var appearance = style.Appearance;
        var id = message.AccessibilityId;
        var rows = new List<Element>();
        var noteIndex = 0;
        foreach (var note in message.ToolNotes.IsDefault ? [] : message.ToolNotes)
        {
            var noteId = $"{id}.tool.{noteIndex++}";
            rows.Add(new Surface(noteId)
            {
                Axis = "horizontal",
                Spacing = 4,
                Alignment = "center",
                Children =
                [
                    AppStyle.Glyph(noteId + ".icon", "book.closed", AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                    style.Text(noteId + ".text", note.Format(Text), TextRole.Caption1, AppTextTone.Secondary),
                ],
            });
        }
        Element body = message.IsTranscribing
            ? style.Text($"{id}.text", Text(NativeConversationText.VoiceTranscribing), TextRole.Body1,
                AppTextTone.Secondary)
            : style.Text($"{id}.text", message.Text, TextRole.Body1);
        if (message.IsVoice)
            // Source demo: a small microphone marks a spoken turn.
            body = new Surface($"{id}.spoken")
            {
                Axis = "horizontal",
                Spacing = 6,
                Alignment = "center",
                Children =
                [
                    new AppSymbol($"{id}.mic")
                    {
                        Name = "mic.fill",
                        ColorLight = AppColors.Secondary.Light,
                        ColorDark = AppColors.Secondary.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                        AccessibilityText = Text(NativeConversationText.Voice),
                    },
                    body,
                ],
            };
        rows.Add(body);
        if (!message.Corrections.IsDefaultOrEmpty)
        {
            var corrections = new List<Element> { new Divider($"{id}.corrections.divider") };
            var index = 0;
            foreach (var correction in message.Corrections)
            {
                var itemId = $"{id}.correction.{index++}";
                var block = new List<Element>
                {
                    new Surface(itemId + ".change")
                    {
                        Axis = "horizontal",
                        Spacing = 4,
                        Children =
                        [
                            style.Text(itemId + ".original", correction.Original ?? string.Empty, TextRole.Small,
                                AppTextTone.Danger, strikethrough: true),
                            style.Text(itemId + ".arrow", "→", TextRole.Small),
                            style.Text(itemId + ".corrected", correction.Corrected ?? string.Empty,
                                TextRole.SmallStrong, AppTextTone.Success),
                        ],
                    },
                };
                if (!string.IsNullOrEmpty(correction.Explanation))
                    block.Add(style.Text(itemId + ".explanation", correction.Explanation, TextRole.Small,
                        AppTextTone.Secondary));
                corrections.Add(new Surface(itemId)
                {
                    Spacing = 2,
                    Alignment = "leading",
                    Children = [.. block],
                });
            }
            rows.Add(new Surface($"{id}.corrections")
            {
                Spacing = 4,
                Alignment = "leading",
                Children = [.. corrections],
            });
        }
        if (message.ShowsComprehension)
            rows.Add(style.Text($"{id}.comprehension", string.Format(CultureInfo.CurrentCulture,
                    Text(NativeConversationText.Comprehension), (int)message.Comprehension), TextRole.Small,
                AppTextTone.Secondary));
        if (message.CanListen)
            rows.Add(new ActionButton($"{id}.listen")
            {
                Style = "plain",
                AccessibilityText = Text(NativeConversationText.Listen),
                Action = () => Fire(token => _presenter.ListenAsync(message.Index, token)),
                Children =
                [
                    new Surface($"{id}.listen.label")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        Alignment = "center",
                        Children =
                        [
                            AppStyle.Glyph($"{id}.listen.icon", "speaker.wave.2", imageScale: AppStyle.SourceImageScale),
                            style.Text($"{id}.listen.text", Text(NativeConversationText.Listen), TextRole.Body2,
                                AppTextTone.Primary),
                        ],
                    },
                ],
            });
        // Source bg-primary bg-opacity-10 for the learner; the card surface for the persona.
        var fill = message.IsUser
            ? new ColorPair(Blend(appearance.Primary.Light, appearance.BodyBackground.Light, 0.1),
                Blend(appearance.Primary.Dark, appearance.BodyBackground.Dark, 0.1))
            : appearance.CardSurface;
        var bubble = new Surface(id)
        {
            Spacing = 4,
            Alignment = "leading",
            PaddingTop = 12,
            PaddingBottom = 12,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = 16,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            Children = [.. rows],
        };
        // Source: a content-sized bubble up to 75% width, learner bubbles on the right.
        var inset = style.ViewportWidth * 0.25;
        return new Surface(id + ".row")
        {
            FlexibleWidth = true,
            FrameAlignment = message.IsUser ? "trailing" : "leading",
            PaddingLeading = message.IsUser ? inset : 0,
            PaddingTrailing = message.IsUser ? 0 : inset,
            Children = [bubble],
        };
    }

    // ---- Footer: audio bar, then the composer or the voice panel ----

    private Surface Footer(NativeConversationState state, AppStyle style, double gutter)
    {
        var children = new List<Element>();
        if (state.IsPlayingAudio)
            children.Add(style.Card(NativeConversationAccess.Audio,
            [
                new Surface(NativeConversationAccess.Audio + ".row")
                {
                    Axis = "horizontal",
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "center",
                    Children =
                    [
                        style.Button(NativeConversationAccess.AudioStop, Text(NativeConversationText.Stop),
                            () => Fire(_presenter.StopAudioAsync), AppButtonRole.Secondary, symbol: "stop.fill",
                            horizontalPadding: 12),
                        style.Text(NativeConversationAccess.Audio + ".text", Text(NativeConversationText.PlayingAudio),
                            TextRole.Caption1, AppTextTone.Secondary),
                        new Surface(NativeConversationAccess.Audio + ".spacer") { FlexibleWidth = true },
                    ],
                },
            ], padding: 8));
        children.Add(state.IsVoiceOn ? VoicePanel(state, style) : Composer(state, style));
        return new Surface("native.conversation.footer")
        {
            Spacing = 8,
            FlexibleWidth = true,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = style.Appearance.BodyBackground.Light,
            FillDark = style.Appearance.BodyBackground.Dark,
            Children = [.. children],
        };
    }

    private Surface Composer(NativeConversationState state, AppStyle style)
    {
        // Only presenter-made draft changes (a quick phrase, a sent turn) replace the field text;
        // typing never round-trips, so a Hangul composition is not replaced.
        if (_typedVersion != state.DraftVersion)
        {
            _typedVersion = state.DraftVersion;
            _typed = state.Draft;
        }
        var placeholder = Text(NativeConversationText.TypeMessage);
        var field = new TextField(NativeConversationAccess.Input)
        {
            LineHeight = AppStyle.InputLineHeight,
            Placeholder = placeholder,
            Value = _typed,
            IsEnabled = state.CanEdit,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            AccessibilityText = placeholder,
            LayoutPriority = 1,
            SubmitBehavior = "dismiss",
            Changed = value =>
            {
                _typed = value;
                _presenter.SetDraft(value);
            },
            Submitted = _ => Fire(_presenter.SendAsync),
        };
        var capsule = new List<Element> { field };
        if (state.IsVoiceAvailable)
            capsule.Add(new ActionButton(NativeConversationAccess.VoiceStart)
            {
                Style = "plain",
                IsEnabled = state.CanStartVoice,
                DisabledOpacity = 0.5,
                MinHeight = ComposerHeight - 8,
                AccessibilityText = Text(NativeConversationText.VoiceStart),
                Action = () => Fire(_presenter.StartVoiceAsync),
                Children = [AppStyle.Glyph(NativeConversationAccess.VoiceStart + ".icon", "waveform",
                    AppColors.Secondary, 19 * style.Appearance.Selection.FontScale)],
            });
        var appearance = style.Appearance;
        var rows = new List<Element>();
        if (state.ShowQuickPhrases)
            rows.Add(new VGrid("native.conversation.quick-phrase-grid")
            {
                Columns = style.ViewportWidth < 600 ? 2 : 4,
                Spacing = 8,
                RowSpacing = 8,
                Children =
                [
                    // Released LazyVGrid cells center a hugging outline button in each column.
                    .. NativeConversationState.QuickPhrases.Select((phrase, index) => ((Element)style.Button(
                        $"{NativeConversationAccess.QuickPhrase}.{index}", phrase,
                        () => Fire(token => _presenter.UseQuickPhraseAsync(index, token)), AppButtonRole.Outline))
                        .Frame(maxWidth: double.PositiveInfinity)),
                ],
            }.Frame(maxWidth: double.PositiveInfinity));
        rows.Add(new Surface(NativeConversationAccess.Composer)
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                // Source chat-quote toggle (its title reuses the placeholder text; native names it).
                // iOS: the released round ComposerIconButton (001c7f55 SourceUiStyle.cs:579-588). macOS:
                // the released btn-ss-secondary btn-sm px-2 (Conversation.razor:158, app.css:607-616), a
                // 44 pt rounded rectangle at the theme radius with 8 pt side padding.
                new ActionButton(NativeConversationAccess.QuickPhrasesToggle)
                {
                    Style = "bootstrap",
                    IsEnabled = state.CanEdit,
                    MinHeight = OperatingSystem.IsMacOS() ? 44 : ComposerHeight,
                    MinWidth = OperatingSystem.IsMacOS() ? 44 : 0,
                    CornerRadius = OperatingSystem.IsMacOS() ? appearance.BootstrapRadius : ComposerHeight / 2,
                    PaddingTop = 0,
                    PaddingBottom = 0,
                    PaddingLeading = OperatingSystem.IsMacOS() ? 8 : 10,
                    PaddingTrailing = OperatingSystem.IsMacOS() ? 8 : 10,
                    FillLight = appearance.CardSurface.Light,
                    FillDark = appearance.CardSurface.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = 1,
                    AccessibilityText = Text(NativeConversationText.QuickPhrases),
                    Action = () => Fire(_presenter.ToggleQuickPhrasesAsync),
                    Children = [AppStyle.Glyph(NativeConversationAccess.QuickPhrasesToggle + ".icon", "quote.bubble",
                        AppColors.Text, 17 * appearance.Selection.FontScale)],
                },
                new Surface(NativeConversationAccess.Composer + ".capsule")
                {
                    Axis = "horizontal",
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "center",
                    MinHeight = ComposerHeight,
                    PaddingTop = 4,
                    PaddingBottom = 4,
                    PaddingLeading = 14,
                    PaddingTrailing = 8,
                    CornerRadius = ComposerHeight / 2,
                    FillLight = appearance.CardSurface.Light,
                    FillDark = appearance.CardSurface.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = 1,
                    Children = [.. capsule],
                },
            ],
        });
        return new Surface("native.conversation.composer.stack")
        {
            Spacing = 8,
            FlexibleWidth = true,
            Children = [.. rows],
        };
    }

    // Voice mode: what is happening (connecting, listening, partner speaking), the input level,
    // the pace menu, and End.
    private Surface VoicePanel(NativeConversationState state, AppStyle style)
    {
        var status = state.Voice switch
        {
            NativeConversationVoice.Connecting => Text(NativeConversationText.VoiceConnecting),
            NativeConversationVoice.PartnerSpeaking => string.Format(CultureInfo.CurrentCulture,
                Text(NativeConversationText.VoiceSpeaking), state.PartnerName),
            _ => Text(NativeConversationText.VoiceListening),
        };
        Element indicator = state.Voice == NativeConversationVoice.Connecting
            ? new Progress(NativeConversationAccess.VoiceStatus + ".progress") { Title = string.Empty, AccessibilityText = status }
            : AppStyle.Glyph(NativeConversationAccess.VoiceStatus + ".icon",
                state.Voice == NativeConversationVoice.PartnerSpeaking ? "speaker.wave.2.fill" : "mic.fill", imageScale: AppStyle.SourceImageScale);
        var appearance = style.Appearance;
        return new Surface(NativeConversationAccess.VoicePanel)
        {
            Axis = "horizontal",
            Spacing = 12,
            FlexibleWidth = true,
            Alignment = "center",
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 16,
            PaddingTrailing = 8,
            CornerRadius = 24,
            FillLight = appearance.CardSurface.Light,
            FillDark = appearance.CardSurface.Dark,
            BorderLight = AppColors.Border.Light,
            BorderDark = AppColors.Border.Dark,
            BorderWidth = 1,
            Children =
            [
                new Surface(NativeConversationAccess.VoicePanel + ".middle")
                {
                    Spacing = 6,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    Children =
                    [
                        new Surface(NativeConversationAccess.VoicePanel + ".status")
                        {
                            Axis = "horizontal",
                            Spacing = 8,
                            Alignment = "center",
                            Children =
                            [
                                indicator,
                                style.Text(NativeConversationAccess.VoiceStatus, status, TextRole.Body2),
                            ],
                        },
                        // Source ConversationScreen.cs:287-289: a 4 pt bar.
                        AppStyle.Bar(NativeConversationAccess.VoiceLevel,
                            state.Voice == NativeConversationVoice.Listening ? state.MicLevel : 0, 1, 4,
                            completion: false, Text(NativeConversationText.VoiceListening)),
                    ],
                },
                PaceMenu(state, style),
                style.Button(NativeConversationAccess.VoiceStop, Text(NativeConversationText.VoiceEnd),
                    () => Fire(_presenter.StopVoiceAsync), AppButtonRole.Secondary, symbol: "stop.fill",
                    horizontalPadding: 12),
            ],
        };
    }

    // The partner's speaking speed and the pause before it answers, each a titled section with
    // the current choice checked.
    private Menu PaceMenu(NativeConversationState state, AppStyle style)
    {
        var culture = CultureInfo.CurrentCulture;
        string Speed(int percent) => string.Format(culture, Text(NativeConversationText.VoiceSpeedOption), percent);
        string Pause(int milliseconds) => string.Format(culture, Text(NativeConversationText.VoicePauseOption),
            (milliseconds / 1000.0).ToString("0.#", culture));
        // Waits for Next runtime: a Menu label symbol size, colour and padding (source 19-point
        // primary slider glyph in a 44-point target, Features/Activities/ConversationScreen.cs:325-329).
        return new Menu(NativeConversationAccess.VoicePace)
        {
            Title = Text(NativeConversationText.VoicePace),
            Symbol = "slider.horizontal.3",
            IconOnly = true,
            AccessibilityText =
                $"{Text(NativeConversationText.VoicePace)}, {Speed(state.VoiceSpeedPercent)}, {Pause(state.VoicePauseMilliseconds)}",
            Children =
            [
                new Section(NativeConversationAccess.VoiceSpeed)
                {
                    Title = Text(NativeConversationText.VoiceSpeed),
                    Children =
                    [
                        .. NativeConversationState.VoiceSpeeds.Select(percent => Choice(
                            $"{NativeConversationAccess.VoiceSpeed}.{percent}", Speed(percent),
                            percent == state.VoiceSpeedPercent, token => _presenter.SetVoiceSpeedAsync(percent, token))),
                    ],
                },
                new Section(NativeConversationAccess.VoicePause)
                {
                    Title = Text(NativeConversationText.VoicePause),
                    Children =
                    [
                        .. NativeConversationState.VoicePauses.Select(milliseconds => Choice(
                            $"{NativeConversationAccess.VoicePause}.{milliseconds}", Pause(milliseconds),
                            milliseconds == state.VoicePauseMilliseconds,
                            token => _presenter.SetVoicePauseAsync(milliseconds, token))),
                    ],
                },
            ],
        };
    }

    /// <summary>Source bg-primary bg-opacity-10: the primary colour at 10% over the page background.</summary>
    internal static string Blend(string foreground, string background, double alpha)
    {
        static (int R, int G, int B) Parse(string hex) => (
            int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        var f = Parse(foreground);
        var b = Parse(background);
        int Mix(int top, int bottom) => (int)Math.Round(top * alpha + bottom * (1 - alpha));
        return string.Create(CultureInfo.InvariantCulture,
            $"#{Mix(f.R, b.R):X2}{Mix(f.G, b.G):X2}{Mix(f.B, b.B):X2}");
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
