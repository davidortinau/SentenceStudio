using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.LearnerMemory;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Starting;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.Views.Sam;

// Source SamView and ApplicationScene.Sam: Sam's panel. The chat page (header actions, the stream
// and the composer pinned under it) and the conversation shelf pushed over it. Texts and
// automation IDs match the old head. Everything goes through the shared NativeSamPresenter.
internal sealed class SamComponent(AppController controller) : Component
{
    /// <summary>Server title cap (CoachHistoryLimits, title max 120).</summary>
    private const int MaxConversationTitleLength = 120;

    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), args);

    private bool _composerFocused;
    private bool _renderedOpen;
    private bool _focusPending;

    /// <summary>The sheet closed without a closed-state render: the next open takes focus again.</summary>
    internal void Dismissed() => _renderedOpen = _focusPending = _composerFocused = false;

    protected override Element Body()
    {
        var state = controller.SamState;
        var style = controller.Style;
        var persona = AppController.Persona(state);
        // Source BeginSamFocusHandoff: when Sam opens, the composer takes focus as soon as the
        // conversation can take text.
        if (state.IsOpen && !_renderedOpen)
            _focusPending = true;
        else if (!state.IsOpen)
            _focusPending = _composerFocused = false;
        _renderedOpen = state.IsOpen;
        // His introduction would be behind the keyboard.
        if (controller.Introduction(IntroducedTab.Sam) is not null)
            _focusPending = false;
        if (_focusPending && !state.ConversationsOpen && ComposerUsable(state))
        {
            _focusPending = false;
            _composerFocused = true;
        }

        var stream = Stream(state, style, persona);
        var scroll = new Scroll("native.sam.scroll")
        {
            Title = persona,
            TitleDisplayMode = "inline",
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            // Source Scroll.anchoredToBottom: the stream's bottom, including its padding, stays in view.
            // His introduction is read from its top.
            ScrollTarget = stream.Children.Length > 0 && !(state.SafeEntries.IsEmpty && controller.Introduction(IntroducedTab.Sam) is not null) ? stream.Key : string.Empty,
            ScrollAnchor = "bottom",
            ScrollRequest = state.Version,
            ScrollAnimated = true,
            ScrollDismissesKeyboard = "interactively",
            Children = [stream],
        };
        var chat = new AppBottomInset("native.sam.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [scroll, Composer(state, style, persona)],
        };
        var toolbar = new List<Element> { chat };
        toolbar.AddRange(HeaderActions(state));
        return new NavigationStack("native.sam.panel")
        {
            Children = [new Toolbar("native.sam.toolbar") { Children = [.. toolbar] }],
            // Source UpdateNoticesPushed: the notifications page is pushed as the shelf is, and
            // waits while the shelf is the pushed page.
            Path = state.ConversationsOpen ? [Conversations(state, style)]
                : controller.IsNoticesPushed ? [NoticesParts.Page(controller, style)]
                : [],
            PathChanged = count =>
            {
                if (count != 0)
                    return;
                if (controller.SamState.ConversationsOpen)
                    controller.SamDo((sam, token) => sam.ToggleConversationsAsync(token));
                else if (controller.IsNoticesPushed)
                    controller.CloseNotices();
            },
        };
    }

    private static bool ComposerUsable(NativeSamState state) =>
        state.IsOpen && !state.ConversationClosed && state.ConversationId is not null
        && state.Status is not (NativeSamStatus.Limited or NativeSamStatus.Unavailable);

    // Source SamView.HeaderActions: the notices bell, conversations, new, compact/expand and close.
    // Each is titled so a toolbar out of room lists it in its "More" menu. Only the bell and Close
    // work while Sam is answering.
    private IEnumerable<ToolbarItem> HeaderActions(NativeSamState state)
    {
        var compact = state.Size == NativeSamPanelSize.Compact;
        ToolbarItem Item(string id, string title, string symbol, Action action, bool enabled, int badge = 0) =>
            new(id + ".item")
            {
                Placement = "primaryAction",
                Children = [new ActionButton(id)
                {
                    Title = title, Symbol = symbol, IsEnabled = enabled, BadgeCount = badge, Action = action,
                }],
            };
        // Source NoticesView.Bell: first in the header, so it is the last to leave it for "More".
        // Source .WithBadge(unread) (ApplicationScene.Sam.cs:398) draws the count on the bell.
        yield return Item(NoticesParts.BellId, NoticeRules.BellLabel(controller.NoticeUnread, Text), "bell",
            controller.ToggleNotices, true, controller.NoticeUnread);
        yield return Item("native.sam.conversations.toggle", Text("Coach_ConversationsToggle"), "list.bullet",
            () => controller.SamDo((sam, token) => sam.ToggleConversationsAsync(token)), !state.Busy);
        yield return Item("native.sam.new", Text("Coach_NewConversation"), "square.and.pencil",
            () => controller.SamDo((sam, token) => sam.NewConversationAsync(token)), !state.Busy);
        yield return Item("native.sam.size", Text(compact ? "Coach_PanelExpand" : "Coach_PanelCompact"),
            compact ? "arrow.up.left.and.arrow.down.right" : "arrow.down.right.and.arrow.up.left",
            controller.ToggleSamSize, !state.Busy);
        yield return Item("native.sam.close", Text("Coach_PanelClose"), "xmark", controller.CloseSam, true);
    }

    // Source SamView.Stream (CoachChatPane): the log and every card that belongs under it.
    private Surface Stream(NativeSamState state, AppStyle style, string persona)
    {
        var items = new List<Element>();
        items.AddRange(AppIntroduction.Card(controller, IntroducedTab.Sam, style.Readable()));
        if (Dispute(state, style) is { } dispute)
            items.Add(dispute);
        if (state.NoticeKey is { } noticeKey && noticeKey != "Coach_Rejected" && noticeKey != "Coach_Stopped")
            items.Add(Notice(style, Text(noticeKey), "native.sam.conversation.notice"));
        if (state.UnreadableCount > 0)
            items.Add(style.Text("native.sam.unreadable", Format("Coach_UnreadableCount", state.UnreadableCount),
                TextRole.Caption1, AppTextTone.Secondary));
        if (state.TranscriptLoading && state.SafeEntries.IsEmpty)
            items.Add(new Progress("native.sam.transcript.loading") { Title = Text("Coach_TranscriptLoading") });

        var entries = state.SafeEntries;
        var lastReceiptIndex = -1;
        for (var index = 0; index < entries.Length; index++)
            if (entries[index].Kind == NativeSamEntryKind.Receipt)
                lastReceiptIndex = index;
        for (var index = 0; index < entries.Length; index++)
            items.Add(Message(state, style, entries[index], index, persona,
                showUndo: state.LatestReceipt is null && state.CanUndo && index == lastReceiptIndex));

        if (state.LatestReceipt is { } receipt)
            items.Add(Receipt(state, style, receipt));
        if (state.Suggestion is { } suggestion)
            items.Add(Suggestion(state, style, suggestion, persona));
        if (state.MemoryCandidate is { } candidate)
            items.Add(MemoryCandidate(state, style, candidate));
        else if (state.MemoryCandidateNoticeKey is { } memoryNotice)
            items.Add(style.Text("native.sam.memory.notice", Text(memoryNotice), TextRole.Caption1,
                AppTextTone.Secondary));
        if (state.NoticeKey is "Coach_Rejected" or "Coach_Stopped")
            items.Add(style.Text("native.sam.outcome", Text(state.NoticeKey), TextRole.Caption1,
                AppTextTone.Secondary));
        if (state.VocabularySet is { } set)
            items.Add(VocabularySet(state, style, set));
        if (state.VocabularySetMessageKey is { } setMessage)
            items.Add(VocabularySetOutcome(state, style, Text(setMessage)));
        if (state.ActivityLaunch is { } launch)
            items.Add(ActivityLaunch(state, style, launch));
        if (state.ShowStarters)
            items.Add(Starters(state, style));
        if (state.ConversationClosed)
            items.Add(Notice(style, Text("Coach_ConversationClosedNotice"), "native.sam.closed"));
        if (StatusRow(state, style, persona) is { } status)
            items.Add(status);

        return new Surface("native.sam.stream")
        {
            Spacing = 12,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            PaddingTop = 12,
            PaddingLeading = 16,
            PaddingBottom = 12,
            PaddingTrailing = 16,
            Children = [.. items],
        };
    }

    // A rounded box at the source radius: the card fill, or the page fill with a border.
    private static Surface Box(string key, Element[] children, double radius, bool bordered = false,
        double vertical = 12, double horizontal = 12, double spacing = 6) => new(key)
    {
        Spacing = spacing,
        Alignment = "leading",
        FlexibleWidth = true,
        FrameAlignment = "leading",
        PaddingTop = vertical,
        PaddingBottom = vertical,
        PaddingLeading = horizontal,
        PaddingTrailing = horizontal,
        CornerRadius = radius,
        FillLight = bordered ? AppColors.Page.Light : AppColors.Card.Light,
        FillDark = bordered ? AppColors.Page.Dark : AppColors.Card.Dark,
        BorderLight = bordered ? AppColors.Border.Light : string.Empty,
        BorderDark = bordered ? AppColors.Border.Dark : string.Empty,
        BorderWidth = bordered ? 1 : 0,
        Children = children,
    };

    // Source SourceUiStyle.Alert / InfoAlert holding several rows: the theme's alert fill and border.
    private static Surface AlertBox(AppStyle style, string key, Element[] children, NativeMessageKind kind,
        bool compact = true, double spacing = 6, string accessibilityText = "")
    {
        var appearance = style.Appearance;
        var (fill, border) = kind switch
        {
            NativeMessageKind.Success => (appearance.SuccessAlertFill, appearance.SuccessAlertBorder),
            NativeMessageKind.Info => (appearance.InfoAlertFill, appearance.InfoAlertBorder),
            _ => (appearance.DangerAlertFill, appearance.DangerAlertBorder),
        };
        var vertical = compact ? 8 : 16;
        return new Surface(key)
        {
            Spacing = spacing,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            AccessibilityText = accessibilityText,
            Children = children,
        };
    }

    // Source SourceUiStyle.TextInput with its accessibility name.
    private static TextField Field(string key, string placeholder, string value, Action<string> changed,
        bool enabled = true) => new(key)
    {
        LineHeight = AppStyle.InputLineHeight,
        Placeholder = placeholder,
        AccessibilityText = placeholder,
        Value = value,
        IsEnabled = enabled,
        Changed = changed,
        PlaceholderColorLight = AppColors.Tertiary.Light,
        PlaceholderColorDark = AppColors.Tertiary.Dark,
    };

    private static ColorPair AlertText(AppStyle style, NativeMessageKind kind) => kind switch
    {
        NativeMessageKind.Success => style.Appearance.SuccessAlertText,
        NativeMessageKind.Info => style.Appearance.InfoAlertText,
        _ => style.Appearance.DangerAlertText,
    };

    private static Surface Notice(AppStyle style, string message, string id) =>
        AlertBox(style, id, [style.Text(id + ".text", message, TextRole.Body2,
            color: AlertText(style, NativeMessageKind.Info))], NativeMessageKind.Info);

    // Source SourceUiStyle.TextLinkButton (SourceUiStyle.cs:243-275), base themes: the Button role in
    // TertiaryText, the title underlined except in sketchy, the glyph at the title size, spacing 4 and
    // the minimum touch height. A full-width link is padded 6/16 and centred; otherwise the second
    // WithPadding replaces the first, so it is padded 6/0 and as wide as its label.
    private static ActionButton LinkButton(AppStyle style, string id, string title, string symbol, Action action,
        bool enabled = true, bool fillsWidth = false)
    {
        var text = style.Text(id + ".title", title, TextRole.Button, AppTextTone.Tertiary,
            underline: style.Appearance.Selection.ThemeId != "sketchy");
        // The source fixes the glyph at the role size; it does not grow with the system text size.
        var glyphSize = Typography.For(TextRole.Button, style.ViewportWidth,
            style.Selection.FontScale, style.Selection.ThemeId).Size;
        return new(id)
        {
            Style = "plain",
            IsEnabled = enabled,
            AccessibilityText = title,
            Action = action,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            Children =
            [
                new Surface(id + ".label")
                {
                    FlexibleWidth = fillsWidth,
                    FrameAlignment = fillsWidth ? "center" : "leading",
                    MinHeight = LayoutMetrics.MinimumTouchHeight,
                    PaddingTop = 6,
                    PaddingBottom = 6,
                    PaddingLeading = fillsWidth ? 16 : 0,
                    PaddingTrailing = fillsWidth ? 16 : 0,
                    Children =
                    [
                        new HStack(id + ".row")
                        {
                            Spacing = 4,
                            Children =
                            [
                                AppStyle.Glyph(id + ".icon", symbol, AppColors.Tertiary, glyphSize),
                                text,
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private static AppFitStack Row(string key, params Element[] children) =>
        new(key) { Spacing = 8, Children = children };

    private Element Message(NativeSamState state, AppStyle style, NativeSamEntry entry, int index,
        string persona, bool showUndo)
    {
        var id = $"native.sam.message.{index}";
        var time = entry.CreatedAtUtc == default ? string.Empty
            : DateTime.SpecifyKind(entry.CreatedAtUtc, DateTimeKind.Utc).ToLocalTime()
                .ToString(Text("Coach_MessageTimeFormat"), CultureInfo.CurrentCulture);
        var learner = entry.Kind == NativeSamEntryKind.Learner;
        var who = learner ? Text("Coach_RoleYou") : persona;
        var meta = entry.IsPending ? $"{who} · {Text("Coach_MessagePending")}"
            : entry.IsFailed ? $"{who} · {Text("Coach_MessageFailed")}"
            : time.Length == 0 ? who : $"{who} · {time}";
        var notice = entry.Kind is NativeSamEntryKind.Notice or NativeSamEntryKind.Receipt;
        ColorPair? body = notice ? AlertText(style, NativeMessageKind.Info) : null;
        var parts = new List<Element>
        {
            style.Text(id + ".meta", meta, TextRole.Caption1, AppTextTone.Secondary),
        };
        switch (entry.Kind)
        {
            case NativeSamEntryKind.Unreadable:
                parts.Add(style.Text(id + ".unreadable", Text("Coach_UnreadableMessage"), TextRole.Body2,
                    AppTextTone.Secondary));
                break;
            case NativeSamEntryKind.Unsupported:
                parts.Add(style.Text(id + ".unsupported", Text("Coach_UnsupportedMessage"), TextRole.Body2,
                    AppTextTone.Secondary));
                break;
            default:
                if (!entry.Blocks.IsDefaultOrEmpty)
                    for (var b = 0; b < entry.Blocks.Length; b++)
                    {
                        var block = entry.Blocks[b];
                        var label = block.Label is { Length: > 0 } custom ? custom
                            : block.Kind == CoachAnswerBlockKind.Answer ? null
                            : Text("Coach_AnswerBlock_" + block.Kind);
                        if (label is not null)
                            parts.Add(style.Text($"{id}.block.{b}.label", label, TextRole.Body2Strong,
                                color: body));
                        parts.Add(style.Text($"{id}.block.{b}", block.Text, TextRole.Body1, color: body,
                            speechLanguage: block.LanguageTag ?? string.Empty));
                    }
                else if (entry.Text.Length > 0)
                    parts.Add(style.Text(id + ".text", entry.Text, TextRole.Body1, color: body));
                var changes = entry.ChangeLines.IsDefault ? [] : entry.ChangeLines;
                for (var c = 0; c < changes.Length; c++)
                    parts.Add(style.Text($"{id}.change.{c}", "• " + changes[c], TextRole.Body2,
                        AppTextTone.Secondary));
                if (!learner && entry.WordList is { Rows.Count: > 0 } words)
                    parts.Add(WordList(style, words, index));
                break;
        }
        if (entry.Limitation is { } limitation)
            parts.Add(Limitation(style, limitation, index));
        if (!learner && RepairKey(entry) is { } repairKey)
        {
            var repair = style.Text($"native.sam.repair.{index}", Text(repairKey), TextRole.Caption1,
                AppTextTone.Secondary);
            parts.Add(new VStack($"native.sam.repair.{index}.region")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 4,
                AccessibilityText = $"{Text("Coach_Repair_RegionLabel")}: {Text(repairKey)}",
                Children = [repair],
            });
        }
        if (!learner && entry.IsSettled && entry.Kind is NativeSamEntryKind.Sam or NativeSamEntryKind.Notice)
            parts.AddRange(MessageActions(state, style, entry, index));
        if (entry.HasEvidence)
        {
            var expanded = state.IsEvidenceExpanded(entry.Id);
            var entryId = entry.Id;
            parts.Add(LinkButton(style, $"native.sam.evidence.toggle.{index}",
                Text(expanded ? "Coach_HideEvidence" : "Coach_ViewEvidence"),
                expanded ? "chevron.up" : "chevron.down",
                () => controller.SamAct(sam => sam.ToggleEvidence(entryId)), fillsWidth: true));
            if (expanded)
                parts.Add(Evidence(style, entry, index));
        }
        if (showUndo)
            parts.Add(style.Button("native.sam.receipt.undo", Text("Coach_Undo"),
                () => controller.SamDo((sam, token) => sam.UndoAsync(token)), AppButtonRole.Outline));
        Element bubble = learner ? Box(id, [.. parts], 12, bordered: true, 10, 12, 4)
            : notice ? AlertBox(style, id, [.. parts], NativeMessageKind.Info, spacing: 4)
            : Box(id, [.. parts], 12, false, 10, 12, 4);
        // A proposed change renders inside the exchange that produced it, never as a dialog.
        if (entry.Write is { } write && state.WriteSurfaceEnabled)
            return new Surface(id + ".exchange")
            {
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "leading",
                Children = [bubble, WriteCard(state, style, write, index)],
            };
        return bubble;
    }

    // Source CoachWordList: the words Sam listed, each row opening the word's editor.
    private Surface WordList(AppStyle style, CoachWordListDto list, int index)
    {
        var heading = Text(CoachWordListHeading.ResourceKey(list));
        var rows = new List<Element>
        {
            style.Text($"native.sam.words.{index}.heading", heading, TextRole.Caption1, AppTextTone.Secondary),
        };
        for (var i = 0; i < list.Rows.Count; i++)
        {
            var row = list.Rows[i];
            var rowId = $"native.sam.words.{index}.{i}";
            var mastery = row.MasteryPercent is { } percent
                ? Format("Coach_WordList_Mastery", percent)
                : Text("Coach_WordList_NotPractised");
            var wordId = row.WordId;
            // The server leaves the meaning out of a word whose answer the learner's screen is
            // hiding (and the word too when the prompt is audio or a photo); the tap shows it.
            var target = string.IsNullOrEmpty(row.TargetTerm) ? Text("Coach_WordList_Word") : row.TargetTerm;
            var native = string.IsNullOrEmpty(row.NativeTerm) ? Text("Coach_WordList_AnswerHidden") : row.NativeTerm;
            rows.Add(new ActionButton(rowId)
            {
                Style = "plain",
                AccessibilityText = $"{target}, {native}, {mastery}",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                FlexibleWidth = true,
                Action = () => controller.SamAct(sam => sam.OpenListedWord(wordId)),
                Children =
                [
                    new Surface(rowId + ".label")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        FlexibleWidth = true,
                        Alignment = "center",
                        Children =
                        [
                            new Surface(rowId + ".terms")
                            {
                                Spacing = 2,
                                Alignment = "leading",
                                FlexibleWidth = true,
                                FrameAlignment = "leading",
                                Children =
                                [
                                    style.Text(rowId + ".target", target, TextRole.Body2Strong, lineLimit: 1),
                                    style.Text(rowId + ".native", native, TextRole.Caption1,
                                        AppTextTone.Secondary, lineLimit: 1),
                                ],
                            },
                            style.Text(rowId + ".mastery", mastery, TextRole.Caption1, AppTextTone.Secondary),
                        ],
                    },
                ],
            });
        }
        return new Surface($"native.sam.words.{index}")
        {
            Spacing = 2,
            FlexibleWidth = true,
            Alignment = "leading",
            Children = [.. rows],
        };
    }

    /// <summary>Source CoachRepairDisclosureNotice: one closed state in, one sentence out.</summary>
    private static string? RepairKey(NativeSamEntry entry) => entry.Limitation is not null ? null
        : entry.Repair switch
        {
            null or CoachRepairDisclosure.None => null,
            CoachRepairDisclosure.AnswerAltered => "Coach_Repair_AnswerAltered",
            CoachRepairDisclosure.RepairSuppressedForLanguage => entry.RepairEvidenceOnScreen
                ? "Coach_Repair_SuppressedForLanguage" : "Coach_Repair_SuppressedForLanguage_NoEvidence",
            _ => entry.RepairEvidenceOnScreen ? "Coach_Repair_Unknown" : "Coach_Repair_Unknown_NoEvidence",
        };

    // Source CoachDisputeNotice: closed codes only, never the learner's words.
    private static Surface? Dispute(NativeSamState state, AppStyle style)
    {
        if (state.Dispute is not { } dispute || dispute.Status == CoachDisputeStatus.Unknown)
            return null;
        var color = AlertText(style, NativeMessageKind.Info);
        var rows = new List<Element>
        {
            style.Text("native.sam.dispute.heading", Text("Coach_Dispute_Heading"), TextRole.Caption1,
                AppTextTone.Secondary),
        };
        var signal = dispute.Signal switch
        {
            CoachDisputeSignal.MeantSomethingElse => "Coach_Dispute_Signal_MeantSomethingElse",
            CoachDisputeSignal.NotWhatIAsked => "Coach_Dispute_Signal_NotWhatIAsked",
            CoachDisputeSignal.WrongClaim => "Coach_Dispute_Signal_WrongClaim",
            CoachDisputeSignal.DifferentCohort => "Coach_Dispute_Signal_DifferentCohort",
            _ => null,
        };
        if (signal is not null)
            rows.Add(style.Text("native.sam.dispute.signal", Text(signal), TextRole.Body2, color: color));
        rows.Add(style.Text("native.sam.dispute.state", Text(dispute.Status switch
        {
            CoachDisputeStatus.ResolvedByReRead => "Coach_Dispute_Resolved_ReRead",
            CoachDisputeStatus.ResolvedByCorrection => "Coach_Dispute_Resolved_Correction",
            CoachDisputeStatus.ResolvedByLimitation => "Coach_Dispute_Resolved_Limitation",
            CoachDisputeStatus.DismissedByLearner => "Coach_Dispute_Dismissed",
            _ => "Coach_Dispute_Open",
        }), TextRole.Body2, color: color));
        return AlertBox(style, "native.sam.dispute", [.. rows], NativeMessageKind.Info, spacing: 4);
    }

    // Source SamView.MessageActions: Copy and the report flag share one row; the report panel
    // opens below it.
    private IEnumerable<Element> MessageActions(NativeSamState state, AppStyle style, NativeSamEntry entry,
        int index)
    {
        var id = entry.Id;
        var copyLabel = state.CopiedMessageId == id ? Text("Coach_Copied")
            : state.CopyFailedMessageId == id ? Text("Coach_CopyFailed") : Text("Coach_Copy");
        var buttons = new List<Element>
        {
            LinkButton(style, $"native.sam.copy.{index}", copyLabel,
                state.CopiedMessageId == id ? "checkmark" : "doc.on.doc", () => controller.CopySamMessage(id)),
        };
        var reportable = state.ReportingAvailable && entry.IsReportable;
        if (reportable && state.IsReported(id))
            buttons.Add(style.Text($"native.sam.reported.{index}", Text("Coach_ReportDone"),
                TextRole.Caption1, AppTextTone.Secondary));
        else if (reportable && state.ReportingMessageId != id)
            buttons.Add(LinkButton(style, $"native.sam.report.{index}", Text("Coach_ReportResponse"), "flag",
                () => controller.SamAct(sam => sam.OpenReport(id)), !state.Busy && !state.ReportBusy));
        yield return new AppFitStack($"native.sam.message.{index}.actions") { Spacing = 12, Children = [.. buttons] };
        if (state.ReportFailedId == id && state.ReportingMessageId != id)
            yield return style.Text($"native.sam.report.failed.{index}", Text("Coach_ReportFailed"),
                TextRole.Caption1, AppTextTone.Danger);
        if (reportable && state.ReportingMessageId == id)
            yield return ReportPanel(state, style, index);
    }

    private static readonly (CoachResponseReportReason Reason, string Key, string Id)[] ReportReasons =
    [
        (CoachResponseReportReason.DidNotAnswer, "Coach_ReportReasonDidNotAnswer", "didnotanswer"),
        (CoachResponseReportReason.IncorrectOrMisleading, "Coach_ReportReasonIncorrect", "incorrect"),
        (CoachResponseReportReason.ExpectedAppAction, "Coach_ReportReasonExpectedAction", "expectedaction"),
        (CoachResponseReportReason.Confusing, "Coach_ReportReasonConfusing", "confusing"),
        (CoachResponseReportReason.Other, "Coach_ReportReasonOther", "other"),
    ];

    // Source CoachReportControl: five closed reasons, no free text, Report and Cancel.
    private Surface ReportPanel(NativeSamState state, AppStyle style, int index)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.report.prompt", Format("Coach_ReportPrompt", AppController.Persona(state)),
                TextRole.Body2Strong, heading: true),
        };
        foreach (var (reason, key, reasonId) in ReportReasons)
        {
            var selected = state.ReportReason == reason;
            var optionId = $"native.sam.report.reason.{reasonId}";
            rows.Add(new ActionButton(optionId)
            {
                Style = "plain",
                IsEnabled = !state.ReportBusy,
                AccessibilityText = Text(key),
                AccessibilitySelected = selected,
                Action = () => controller.SamAct(sam => sam.SelectReportReason(reason)),
                Children =
                [
                    new HStack(optionId + ".label")
                    {
                        Children =
                        [
                            AppStyle.Glyph(optionId + ".icon", selected ? "largecircle.fill.circle" : "circle", imageScale: AppStyle.SourceImageScale),
                            style.Text(optionId + ".title", Text(key), TextRole.Body2),
                        ],
                    },
                ],
            });
        }
        if (state.ReportFailedId == state.ReportingMessageId)
            rows.Add(style.Text($"native.sam.report.panel.failed.{index}", Text("Coach_ReportFailed"),
                TextRole.Caption1, AppTextTone.Danger));
        rows.Add(Row("native.sam.report.buttons",
            style.Button("native.sam.report.submit", Text(state.ReportBusy ? "Coach_ReportSubmitting" : "Coach_ReportSubmit"),
                () => controller.SamDo((sam, token) => sam.SubmitReportAsync(token)),
                enabled: state.ReportReason is not null && !state.ReportBusy),
            style.Button("native.sam.report.cancel", Text("Coach_ReportCancel"),
                () => controller.SamAct(sam => sam.CancelReport()), AppButtonRole.Secondary,
                enabled: !state.ReportBusy)));
        return Box("native.sam.report.panel", [.. rows], 8, bordered: true, 8, 10);
    }

    // Source SamWriteCard: one element that moves through its states in place.
    private Surface WriteCard(NativeSamState state, AppStyle style, CoachWriteOperationDto write, int index)
    {
        var now = DateTime.UtcNow;
        var operationId = write.OperationId;
        var unavailable = state.IsWriteUnavailable(operationId);
        var stage = NativeSamWritePresentation.Stage(write, state.ActiveWriteId == operationId,
            state.ConfirmingWriteId == operationId, now, unavailable);
        var busy = state.WriteBusyId == operationId;
        var prefix = $"native.sam.write.{index}";
        var rows = new List<Element>
        {
            new Surface(prefix + ".heading")
            {
                Axis = "horizontal",
                Spacing = 6,
                FlexibleWidth = true,
                Alignment = "center",
                Children =
                [
                    AppStyle.Glyph(prefix + ".icon", WriteIcon(stage), AppColors.Text, imageScale: AppStyle.SourceImageScale),
                    new Surface(prefix + ".title.box")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children = [style.Text(prefix + ".title", Text(NativeSamWritePresentation.HeadingKey(write.ChangeKind)),
                            TextRole.Body1Strong, heading: true)],
                    },
                    style.Text(prefix + ".state", Text(NativeSamWritePresentation.StateKey(stage)),
                        TextRole.Caption1, AppTextTone.Secondary),
                ],
            },
            style.Text(prefix + ".summary", NativeSamWritePresentation.Summary(write) is { Length: > 0 } summary
                ? summary : Text("Coach_WriteUnreadableHint"), TextRole.Body2),
        };
        var lineIndex = 0;
        foreach (var line in NativeSamWritePresentation.Lines(write))
            rows.Add(style.Text($"{prefix}.line.{lineIndex++}", "• " + line, TextRole.Caption1,
                AppTextTone.Secondary));
        var noteIndex = 0;
        void Note(string key, AppTextTone tone = AppTextTone.Secondary) =>
            rows.Add(style.Text($"{prefix}.note.{noteIndex++}", Text(key), TextRole.Caption1, tone));
        string Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime()
            .ToString("t", CultureInfo.CurrentCulture);
        switch (stage)
        {
            case NativeSamWriteStage.Proposed:
                Note("Coach_WriteNothingChangedYet");
                if (NativeSamWritePresentation.ShowsIrreversibleWarning(write, stage))
                    Note("Coach_WriteIrreversibleNotice", AppTextTone.Danger);
                else if (NativeSamWritePresentation.ShowsReversibleNote(write, stage))
                    Note("Coach_WriteReversibleNotice");
                if (write.RequiresConfirmation)
                    Note("Coach_WriteProtectedNotice");
                break;
            case NativeSamWriteStage.ConfirmationRequired:
                var confirm = new List<Element>
                {
                    style.Text(prefix + ".confirm.title", Text("Coach_WriteConfirmTitle"), TextRole.Body2Strong,
                        heading: true),
                    style.Text(prefix + ".confirm.intro", Text("Coach_WriteConfirmIntro"), TextRole.Caption1),
                };
                if (NativeSamWritePresentation.ShowsIrreversibleWarning(write, stage))
                    confirm.Add(style.Text(prefix + ".confirm.irreversible", Text("Coach_WriteIrreversibleNotice"),
                        TextRole.Caption1, AppTextTone.Danger));
                if (state.ConfirmationExpiresAtUtc is { } closes)
                    confirm.Add(style.Text(prefix + ".confirm.expires", Format("Coach_WriteConfirmExpiresAt", Local(closes)),
                        TextRole.Caption1, AppTextTone.Secondary));
                rows.Add(Box(prefix + ".confirmstep", [.. confirm], 8, bordered: true, 8, 8, 4));
                break;
            case NativeSamWriteStage.Applied:
                if (write.Receipt is { UndoExpiresAtUtc: { } undoCloses }
                    && NativeSamWritePresentation.ShowsUndo(write, stage, now, unavailable))
                    rows.Add(style.Text(prefix + ".undowindow", Format("Coach_WriteUndoWindow", Local(undoCloses)),
                        TextRole.Caption1, AppTextTone.Secondary));
                break;
            default:
                if (NativeSamWritePresentation.HintKey(stage) is { } hint)
                    Note(hint);
                break;
        }
        if (state.WriteErrorId == operationId && state.WriteErrorKey is { } error)
            rows.Add(style.Text(prefix + ".error", Text(error), TextRole.Caption1, AppTextTone.Danger));

        var enabled = !busy && state.WriteBusyId is null && !state.Busy;
        var buttons = new List<Element>();
        void Add(string suffix, string title, AppButtonRole role, Action action) =>
            buttons.Add(style.Button($"{prefix}.{suffix}", title, action, role, enabled));
        if (NativeSamWritePresentation.ShowsAccept(write, stage))
            Add("accept", Text(busy ? "Coach_WriteBusy" : "Coach_WriteAccept"), AppButtonRole.Primary,
                () => controller.SamDo((sam, token) => sam.AcceptWriteAsync(operationId, token)));
        if (NativeSamWritePresentation.ShowsReview(write, stage))
            Add("review", Text(busy ? "Coach_WriteBusy" : "Coach_WriteReview"), AppButtonRole.Primary,
                () => controller.SamDo((sam, token) => sam.BeginWriteConfirmationAsync(operationId, token)));
        if (stage == NativeSamWriteStage.ConfirmationRequired)
        {
            Add("confirm", Text(busy ? "Coach_WriteBusy" : "Coach_WriteConfirm"), AppButtonRole.Danger,
                () => controller.SamDo((sam, token) => sam.ConfirmWriteAsync(token)));
            Add("cancelconfirm", Text("Coach_WriteCancelConfirm"), AppButtonRole.Secondary,
                () => controller.SamAct(sam => sam.CancelWriteConfirmation()));
        }
        if (NativeSamWritePresentation.ShowsDecline(stage) && stage != NativeSamWriteStage.ConfirmationRequired)
            Add("decline", Text("Coach_WriteDecline"), AppButtonRole.Secondary,
                () => controller.SamDo((sam, token) => sam.DeclineWriteAsync(operationId, token)));
        if (NativeSamWritePresentation.ShowsUndo(write, stage, now, unavailable))
            Add("undo", Text(busy ? "Coach_WriteBusy" : "Coach_WriteUndo"), AppButtonRole.Secondary,
                () => controller.SamDo((sam, token) => sam.UndoWriteAsync(operationId, token)));
        if (NativeSamWritePresentation.ShowsRefresh(stage))
            Add("refresh", Text("Coach_WriteRefreshAction"), AppButtonRole.Secondary,
                () => controller.SamDo((sam, token) => sam.RefreshWriteAsync(operationId, token)));
        if (buttons.Count > 0)
            rows.Add(AppFlowLayout.Make(prefix + ".buttons", 8, 8, [.. buttons]));
        return stage is NativeSamWriteStage.Applied
            ? AlertBox(style, prefix, [.. rows], NativeMessageKind.Success)
            : Box(prefix, [.. rows], 12);
    }

    private static string WriteIcon(NativeSamWriteStage stage) => stage switch
    {
        NativeSamWriteStage.Applied => "checkmark.circle",
        NativeSamWriteStage.Undone => "arrow.counterclockwise",
        NativeSamWriteStage.Declined => "minus.circle",
        NativeSamWriteStage.Expired or NativeSamWriteStage.Superseded => "clock.arrow.circlepath",
        NativeSamWriteStage.Failed => "xmark.circle",
        NativeSamWriteStage.InDoubt => "hourglass",
        NativeSamWriteStage.ConfirmationRequired => "exclamationmark.shield",
        NativeSamWriteStage.Unreadable or NativeSamWriteStage.Unavailable => "questionmark.circle",
        _ => "square.and.pencil",
    };

    // Source CoachMemoryCandidateCard: Save, Edit, Only this chat, Not now.
    private Surface MemoryCandidate(NativeSamState state, AppStyle style, CoachMemoryFactDto fact)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.memory.title", Text("Coach_MemoryCandidateTitle"), TextRole.Body1Strong,
                heading: true),
            style.Text("native.sam.memory.value", fact.DisplayText, TextRole.Body2),
            style.Text("native.sam.memory.scope", $"{Text("Coach_MemoryScopeLabel")}: {MemoryScope(fact)}",
                TextRole.Caption1, AppTextTone.Secondary),
        };
        var busy = state.MemoryCandidateBusy;
        if (state.MemoryCandidateEdit is { } editing)
        {
            rows.Add(style.InputBox("native.sam.memory.editbox", Field("native.sam.memory.editfield",
                Text("Coach_MemoryEditLabel"), editing,
                value => controller.SamAct(sam => sam.SetMemoryCandidateEdit(value)))));
            rows.Add(Row("native.sam.memory.editbuttons",
                style.Button("native.sam.memory.saveedited", Text("Coach_MemorySaveEdited"),
                    () => controller.SamDo((sam, token) => sam.SaveEditedMemoryCandidateAsync(token)),
                    enabled: !busy && !string.IsNullOrWhiteSpace(editing)),
                style.Button("native.sam.memory.canceledit", Text("Coach_Cancel"),
                    () => controller.SamAct(sam => sam.CancelMemoryCandidateEdit()), AppButtonRole.Secondary,
                    enabled: !busy)));
        }
        else
        {
            var decline = () => controller.SamDo((sam, token) => sam.DeclineMemoryCandidateAsync(token));
            var buttons = new List<Element>
            {
                style.Button("native.sam.memory.save", Text("Coach_MemorySave"),
                    () => controller.SamDo((sam, token) => sam.SaveMemoryCandidateAsync(token)), enabled: !busy),
            };
            if (fact.Kind == CoachMemoryKind.PersistentStudyGoal)
                buttons.Add(style.Button("native.sam.memory.edit", Text("Coach_MemoryEdit"),
                    () => controller.SamAct(sam => sam.BeginMemoryCandidateEdit()), AppButtonRole.Secondary,
                    enabled: !busy));
            buttons.Add(style.Button("native.sam.memory.onlythischat", Text("Coach_MemoryOnlyThisChat"), decline,
                AppButtonRole.Secondary, enabled: !busy));
            buttons.Add(style.Button("native.sam.memory.notnow", Text("Coach_MemoryNotNow"), decline,
                AppButtonRole.Secondary, enabled: !busy));
            rows.Add(AppFlowLayout.Make("native.sam.memory.buttons", 8, 8, [.. buttons]));
        }
        if (state.MemoryCandidateNoticeKey is { } notice)
            rows.Add(style.Text("native.sam.memory.notice", Text(notice), TextRole.Caption1,
                AppTextTone.Secondary));
        rows.Add(style.Text("native.sam.memory.explainer", Text("Coach_MemoryCandidateExplainer"),
            TextRole.Caption1, AppTextTone.Secondary));
        return Box("native.sam.memory.candidate", [.. rows], 12);
    }

    internal static string MemoryScope(CoachMemoryFactDto fact) =>
        fact.Scope == CoachMemoryScope.Global ? Text("Coach_MemoryScopeGlobal")
        : string.IsNullOrWhiteSpace(fact.TargetLanguageCode) ? Text("Coach_MemoryScopeLanguage")
        : Format("Coach_MemoryScopeLanguageNamed", fact.TargetLanguageCode);

    private static Surface Evidence(AppStyle style, NativeSamEntry entry, int index)
    {
        var id = $"native.sam.evidence.{index}";
        var rows = new List<Element>
        {
            style.Text(id + ".heading", Text("Coach_Evidence"), TextRole.Body2Strong, heading: true),
        };
        var dateFormat = Text("Coach_EvidenceDateFormat");
        for (var e = 0; e < entry.Evidence.Length; e++)
        {
            var evidence = entry.Evidence[e];
            var key = $"{id}.{e}";
            var card = NativeSamEvidenceText.Describe(evidence, Text, FormatValue);
            rows.Add(style.Text(key + ".label", card.Heading, TextRole.Body2Strong));
            rows.Add(style.Text(key + ".window", Format("Coach_EvidenceWindow",
                    evidence.WindowStartDate.ToString(dateFormat, CultureInfo.CurrentCulture),
                    evidence.WindowEndDate.ToString(dateFormat, CultureInfo.CurrentCulture)),
                TextRole.Caption1, AppTextTone.Secondary));
            if (card.Summary.Length > 0)
                rows.Add(style.Text(key + ".summary", card.Summary, TextRole.Body2));
            var v = 0;
            foreach (var line in card.ValueLines)
                rows.Add(style.Text($"{key}.value.{v++}", line, TextRole.Body2, AppTextTone.Secondary));
            if (evidence.WithheldCount is > 0)
                rows.Add(style.Text(key + ".withheld", Format("Coach_EvidenceWithheld", evidence.WithheldCount),
                    TextRole.Caption1, AppTextTone.Secondary));
        }
        return Box(id, [.. rows], 8, bordered: true, 8, 10, 4);
    }

    private static string FormatValue(CoachEvidenceValueDto value) => value.Unit switch
    {
        CoachEvidenceUnit.Minutes => Format("Coach_PracticeMinutes", Math.Round(value.Value)),
        CoachEvidenceUnit.Percent => (value.Value / 100).ToString("P0", CultureInfo.CurrentCulture),
        _ => Math.Round(value.Value, 1).ToString(CultureInfo.CurrentCulture),
    };

    // Source CoachLimitationCard (T variant without export): the typed refusal.
    private static Surface Limitation(AppStyle style, CoachLimitationDto limitation, int index)
    {
        var id = $"native.sam.limitation.{index}";
        var color = AlertText(style, NativeMessageKind.Info);
        var n = 0;
        var rows = new List<Element>();
        void Line(string value, TextRole role, bool heading = false) =>
            rows.Add(style.Text($"{id}.{n++}", value, role, heading: heading, color: color));
        Line(Text(limitation.Code == CoachLimitationCode.Unknown
            ? "Coach_Limitation_Unknown_Heading" : "Coach_Limitation_" + limitation.Code), TextRole.Body2Strong, true);
        if (limitation.AffectedCount is > 0 and var count)
            Line($"{Text("Coach_Limitation_AffectedItems")}: {count}", TextRole.Body2);
        if (limitation.Destination is { } destination && destination.Route != CoachRouteName.Unknown)
        {
            Line(Text("Coach_Route_" + destination.Route), TextRole.Body2Strong);
            rows.Add(style.Text($"{id}.{n++}", Text("Coach_Limitation_SideEffectHeading"), TextRole.Caption1,
                AppTextTone.Secondary));
            Line(Text(destination.SideEffect == CoachRouteSideEffect.Unknown
                ? "Coach_RouteEffect_Unknown" : "Coach_RouteEffect_" + destination.SideEffect), TextRole.Body2);
        }
        var alternatives = limitation.Alternatives
            .Where(code => code is not (CoachAlternativeCode.Unknown or CoachAlternativeCode.ExportBeforeRemoving))
            .ToArray();
        if (alternatives.Length > 0)
        {
            Line(Text("Coach_Limitation_AlternativesHeading"), TextRole.Body2Strong);
            foreach (var alternative in alternatives)
                Line("• " + Text("Coach_Alternative_" + alternative), TextRole.Body2);
        }
        var rungs = limitation.HintLadder.Where(rung => rung.Kind != CoachHintKind.Unknown).ToArray();
        if (rungs.Length > 0)
        {
            Line(Text("Coach_Limitation_HintLadderHeading"), TextRole.Body2Strong);
            foreach (var rung in rungs.OrderBy(rung => rung.Rung))
                Line("• " + Text("Coach_Hint_" + rung.Kind), TextRole.Body2);
        }
        if (limitation.ShorterSession is { } shorter)
            Line($"{Text("Coach_Limitation_ShorterSession")}: {shorter.SuggestedItemCount} / {shorter.FullItemCount}",
                TextRole.Body2);
        return AlertBox(style, id, [.. rows], NativeMessageKind.Info, spacing: 4,
            accessibilityText: Text("Coach_Limitation_RefusalRegionLabel"));
    }

    // Source CoachSuggestionCard: one action pair; nothing changes until Accept.
    private Surface Suggestion(NativeSamState state, AppStyle style, PendingCoachSuggestionDto suggestion,
        string persona)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.suggestion.label", Text("Coach_SuggestionLabel"), TextRole.Body2Strong,
                heading: true),
            style.Text("native.sam.suggestion.rationale", suggestion.VocabularyFocus is { } focus
                    ? Format("Coach_FocusSuggestionSummary", focus.DisplayLabel).Replace(Text("Coach_RoleCoach"), persona)
                    : suggestion.Rationale, TextRole.Body1),
        };
        var diff = suggestion.Preview;
        var changes = new List<string>();
        if (diff.AddedItemCount > 0) changes.Add($"{Text("Coach_ChangeAdded")}: {diff.AddedItemCount}");
        if (diff.RemovedItemCount > 0) changes.Add($"{Text("Coach_ChangeRemoved")}: {diff.RemovedItemCount}");
        if (diff.AdjustedItemCount > 0) changes.Add($"{Text("Coach_ChangeAdjusted")}: {diff.AdjustedItemCount}");
        var kept = diff.PreservedCompletedItemCount + diff.PreservedInProgressItemCount;
        if (kept > 0) changes.Add($"{Text("Coach_ChangeKept")}: {kept}");
        changes.Add(Format("Coach_PlanTotalMinutes", diff.EstimatedMinutesAfter));
        rows.Add(style.Text("native.sam.suggestion.preview", string.Join(" · ", changes), TextRole.Caption1,
            AppTextTone.Secondary));
        if (suggestion.VocabularyFocus is { } words && words.Words.Count > 0)
        {
            rows.Add(style.Text("native.sam.suggestion.focus", Text("Coach_FocusProposed"), TextRole.Body2Strong));
            for (var w = 0; w < words.Words.Count; w++)
            {
                var word = words.Words[w];
                rows.Add(style.Text($"native.sam.suggestion.word.{w}", word.DisplayText is { Length: > 0 } display
                    ? $"{word.TargetText} — {display}" : word.TargetText, TextRole.Body2));
            }
        }
        if (state.ClarifyingQuestion is { } question)
            rows.Add(style.Text("native.sam.suggestion.clarification", question, TextRole.Body1));
        rows.Add(new HStack("native.sam.suggestion.buttons")
        {
            Children =
            [
                style.Button("native.sam.suggestion.accept", Text("Coach_Accept"),
                    () => controller.SamDo((sam, token) => sam.AcceptSuggestionAsync(token)), enabled: !state.Busy),
                style.Button("native.sam.suggestion.reject", Text("Coach_Reject"),
                    () => controller.SamDo((sam, token) => sam.RejectSuggestionAsync(token)), AppButtonRole.Secondary,
                    enabled: !state.Busy),
            ],
        });
        return Box("native.sam.suggestion", [.. rows], 12);
    }

    // Source CoachChangeReceipt: what changed and what was kept, with Undo on the latest.
    private Surface Receipt(NativeSamState state, AppStyle style, CoachChangeReceiptDto receipt)
    {
        var color = AlertText(style, NativeMessageKind.Success);
        var undone = receipt.Revision.Source == CoachRevisionSource.Undo;
        var rows = new List<Element>
        {
            style.Text("native.sam.receipt.label", Text("Coach_ReceiptLabel"), TextRole.Body2Strong,
                heading: true, color: color),
            style.Text("native.sam.receipt.summary", undone ? Text("Coach_ReceiptUndone")
                : Format("Coach_ReceiptUpdated", receipt.ReplacedItemCount, receipt.PreservedCompletedItemCount,
                    receipt.PreservedMinutesSpent), TextRole.Body1, color: color),
        };
        if (receipt.VocabularyFocus.Status == CoachVocabularyFocusStatus.Cleared)
            rows.Add(style.Text("native.sam.receipt.focus", Text("Coach_FocusRemoved"), TextRole.Body2,
                color: color));
        else if (receipt.VocabularyFocus is { Status: CoachVocabularyFocusStatus.Applied
                     or CoachVocabularyFocusStatus.Restored, Focus: { } focus })
        {
            rows.Add(style.Text("native.sam.receipt.focus", Text(receipt.VocabularyFocus.Status
                    == CoachVocabularyFocusStatus.Restored ? "Coach_FocusRestored" : "Coach_FocusApplied"),
                TextRole.Body2Strong, color: color));
            for (var w = 0; w < focus.Words.Count; w++)
                rows.Add(style.Text($"native.sam.receipt.word.{w}", focus.Words[w].TargetText, TextRole.Body2,
                    color: color));
        }
        if (!undone && state.CanUndo && state.UndoRevisionId == receipt.Revision.RevisionId)
            rows.Add(style.Button("native.sam.receipt.undo", Text("Coach_Undo"),
                () => controller.SamDo((sam, token) => sam.UndoAsync(token)), AppButtonRole.Outline,
                enabled: !state.Busy));
        return AlertBox(style, "native.sam.receipt", [.. rows], NativeMessageKind.Success);
    }

    // Source CoachStarterPrompts: common requests from Sam's help list, sent as messages.
    private Surface Starters(NativeSamState state, AppStyle style)
    {
        var buttons = NativeSamStarters.For(state).Select(starter =>
        {
            var title = Text(NativeSamStarters.TextKey(starter));
            return (Element)style.Button("native.sam.chip." + NativeSamStarters.AutomationId(starter), title,
                () => controller.SamDo((sam, token) => sam.SendStarterAsync(starter, title, token)),
                AppButtonRole.Outline, enabled: !state.Busy);
        }).ToArray();
        return new Surface("native.sam.chips")
        {
            Spacing = 6,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children =
            [
                style.Text("native.sam.chips.caption", Text("Coach_StarterPrompts"), TextRole.Caption1,
                    AppTextTone.Secondary),
                AppFlowLayout.Make("native.sam.chips.flow", 8, 8, buttons),
            ],
        };
    }

    // Source CoachVocabularySetCard, with the English-only strings localized.
    private Surface VocabularySet(NativeSamState state, AppStyle style, CoachVocabularySetProposal set)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.vocabset.title", set.Title, TextRole.Body1Strong, heading: true),
            style.Text("native.sam.vocabset.intro", Format("NativeSam_VocabularySetIntro", set.Terms.Count),
                TextRole.Caption1, AppTextTone.Secondary),
        };
        for (var index = 0; index < set.Terms.Count; index++)
            rows.Add(style.Text($"native.sam.vocabset.term.{index}",
                $"{index + 1}. {set.Terms[index].TargetTerm} — {set.Terms[index].NativeTerm}", TextRole.Body2));
        rows.Add(Row("native.sam.vocabset.buttons",
            style.Button("native.sam.vocabset.approve", Text(state.VocabularySetBusy
                    ? "NativeSam_VocabularySetSaving" : "NativeSam_VocabularySetApprove"),
                () => controller.SamDo((sam, token) => sam.ApproveVocabularySetAsync(token)),
                enabled: !state.VocabularySetBusy),
            style.Button("native.sam.vocabset.decline", Text("NativeSam_VocabularySetDecline"),
                () => controller.SamDo((sam, token) => sam.DeclineVocabularySetAsync(token)), AppButtonRole.Secondary,
                enabled: !state.VocabularySetBusy)));
        return Box("native.sam.vocabset", [.. rows], 12, spacing: 4);
    }

    private Surface VocabularySetOutcome(NativeSamState state, AppStyle style, string message)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.vocabset.outcome", message, TextRole.Body2,
                color: AlertText(style, NativeMessageKind.Info)),
        };
        if (state.ApprovedResourceId is not null)
            rows.Add(style.Button("native.sam.vocabset.start", Text("NativeSam_VocabularySetStart"),
                () => controller.SamAct(sam => sam.StartVocabularyReview())));
        return AlertBox(style, "native.sam.vocabset.outcome.box", [.. rows], NativeMessageKind.Info);
    }

    // Source CoachActivityLaunchCard: what Sam is opening. While it counts down, Cancel with a bar
    // draining; otherwise Start and Not now.
    private Surface ActivityLaunch(NativeSamState state, AppStyle style, CoachActivityLaunchDto launch)
    {
        var name = Text(CoachActivityRoutes.TitleKey(launch.Activity));
        var rows = new List<Element>
        {
            style.Text("native.sam.activity.title", Format("Coach_ActivityLaunch_Title", name),
                TextRole.Body2Strong),
        };
        var details = string.Join(" · ", new[] { launch.Language, launch.ScenarioName }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        if (details.Length > 0)
            rows.Add(style.Text("native.sam.activity.details", details, TextRole.Caption1,
                AppTextTone.Secondary));
        if (state.ActivityCountdown is { } remaining)
        {
            var countdown = Format("Coach_ActivityLaunch_Countdown", remaining);
            rows.Add(style.Button("native.sam.activity.cancel", Text("Common_Cancel"),
                () => controller.SamAct(sam => sam.CancelActivityCountdown()), AppButtonRole.Outline,
                accessibilityText: Format("Coach_ActivityLaunch_CancelLabel", name)));
            // Source SamView.cs:973-975: a 4 pt bar.
            rows.Add(AppStyle.Bar("native.sam.activity.countdown", remaining,
                NativeSamPresenter.ActivityCountdownSeconds, 4, completion: false, countdown));
        }
        else
            rows.Add(new HStack("native.sam.activity.buttons")
            {
                Children =
                [
                    style.Button("native.sam.activity.start", Text("Coach_ActivityLaunch_Start"),
                        () => controller.SamAct(sam => sam.StartActivityLaunch())),
                    style.Button("native.sam.activity.dismiss", Text("Coach_ActivityLaunch_NotNow"),
                        () => controller.SamAct(sam => sam.DismissActivityLaunch()), AppButtonRole.Outline),
                ],
            });
        return Box("native.sam.activity", [.. rows], 12);
    }

    // Source CoachStateNotice: stage rows and typed state notices.
    private Surface? StatusRow(NativeSamState state, AppStyle style, string persona)
    {
        var rows = new List<Element>();
        string? message;
        var danger = false;
        switch (state.Status)
        {
            case NativeSamStatus.Opening:
            case NativeSamStatus.Resuming:
                rows.Add(new Progress("native.sam.status.progress") { AccessibilityText = Text("Coach_Resuming") });
                message = Text("Coach_Resuming");
                break;
            case NativeSamStatus.Running:
            case NativeSamStatus.Applying:
            case NativeSamStatus.Undoing:
                rows.Add(new Progress("native.sam.status.progress") { AccessibilityText = Text("Coach_StageReading") });
                message = state.StillWorking ? Text("Coach_StageStillWorking")
                    : Text(state.Status switch
                    {
                        NativeSamStatus.Applying => "Coach_StageApplying",
                        NativeSamStatus.Undoing => "Coach_StageUndoing",
                        _ => "Coach_StageReading",
                    });
                break;
            case NativeSamStatus.Offline: message = Text("Coach_Offline"); break;
            case NativeSamStatus.Failed:
                message = state.FailureKey is { } failure ? Format(failure, persona) : Text("Coach_Failed");
                danger = true;
                break;
            case NativeSamStatus.Incomplete: message = Text("Coach_Incomplete"); break;
            case NativeSamStatus.Limited: message = Format("Coach_Limited", Text("Coach_LimitResetTomorrow")); break;
            case NativeSamStatus.Expired: message = Text("Coach_Expired"); break;
            case NativeSamStatus.Unavailable: message = Text("Coach_SettingsUnavailable"); break;
            case NativeSamStatus.PlanChangedElsewhere: message = Text("Coach_StatusOutOfDate"); break;
            case NativeSamStatus.InputTooLong:
                message = Format("Coach_InputTooLong", CoachConstraintLimits.MaxTurnTextLength);
                break;
            case NativeSamStatus.ClarificationLimitReached: message = Text("Coach_ClarificationLimit"); break;
            case NativeSamStatus.SyncRequired: message = Format("NativeSam_SyncRequired", persona); break;
            default:
                return null;
        }
        var plain = state.Busy || state.Status is NativeSamStatus.Opening or NativeSamStatus.Resuming;
        var kind = danger ? NativeMessageKind.Error : NativeMessageKind.Info;
        rows.Add(style.Text("native.sam.status.text", message, TextRole.Body2,
            color: plain ? (danger ? null : null) : AlertText(style, kind),
            tone: danger ? AppTextTone.Danger : AppTextTone.Body));
        var buttons = new List<Element>();
        if (state.CanStop && state.Busy)
            buttons.Add(style.Button("native.sam.stop", Text("Coach_Stop"),
                () => controller.SamDo((sam, token) => sam.StopAsync(token)), AppButtonRole.Outline));
        if (!state.Busy && state.CanRetry)
            buttons.Add(style.Button("native.sam.retry", Text(state.CanRecover ? "Coach_TurnRecover" : "Coach_TryAgain"),
                () => controller.SamDo((sam, token) => sam.RetryAsync(token))));
        if (!state.Busy && state.Status == NativeSamStatus.PlanChangedElsewhere)
        {
            buttons.Add(style.Button("native.sam.reloadplan", Text("Coach_ReloadPlan"),
                () => controller.SamDo((sam, token) => sam.ReloadPlanAsync(token))));
            buttons.Add(style.Button("native.sam.keepchatting", Text("Coach_KeepChatting"),
                () => controller.SamAct(sam => sam.DismissNotice()), AppButtonRole.Secondary));
        }
        else if (!state.Busy && state.Status == NativeSamStatus.Expired)
            buttons.Add(style.Button("native.sam.startnew", Text("Coach_StartNew"),
                () => controller.SamDo((sam, token) => sam.NewConversationAsync(token))));
        if (buttons.Count > 0)
            rows.Add(Row("native.sam.status.buttons", [.. buttons]));
        if (plain)
            return new Surface("native.sam.status")
            {
                Spacing = 6,
                Alignment = "leading",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                PaddingTop = 4,
                PaddingBottom = 4,
                PaddingLeading = 4,
                PaddingTrailing = 4,
                Children = [.. rows],
            };
        return AlertBox(style, "native.sam.status", [.. rows], kind);
    }

    // Source CoachComposer: the 500-character limit with its counter; Send is off when empty or over.
    private Surface Composer(NativeSamState state, AppStyle style, string persona)
    {
        var usable = ComposerUsable(state);
        var field = new TextField("native.sam.composer")
        {
            LineHeight = AppStyle.InputLineHeight,
            Placeholder = Text("Coach_ComposerPlaceholder"),
            Value = state.Draft,
            IsEnabled = usable,
            Changed = value => controller.SamAct(sam => sam.SetDraft(value)),
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            AccessibilityText = Format("Coach_ComposerLabelNamed", persona),
            Focused = _composerFocused,
            FocusChanged = focused => _composerFocused = focused,
            Submitted = _ =>
            {
                if (controller.SamState.CanSend)
                    controller.SamDo((sam, token) => sam.SendAsync(token));
            },
        };
        return new Surface("native.sam.composer.region")
        {
            Spacing = 2,
            Alignment = "leading",
            FlexibleWidth = true,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            FillLight = AppColors.Page.Light,
            FillDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.sam.composer.row")
                {
                    Axis = "horizontal",
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "center",
                    Children =
                    [
                        style.InputBox("native.sam.composer.box", field),
                        new ActionButton("native.sam.send")
                        {
                            Style = "plain",
                            IsEnabled = state.CanSend,
                            AccessibilityText = Text("Coach_Send"),
                            Action = () => controller.SamDo((sam, token) => sam.SendAsync(token)),
                            Children = [AppStyle.Glyph("native.sam.send.icon", "arrow.up.circle.fill",
                                state.CanSend ? AppColors.PrimaryText : AppColors.Tertiary, 30)],
                        },
                    ],
                },
                style.Text("native.sam.counter", Format("Coach_InputCounter", state.DraftLength,
                        CoachConstraintLimits.MaxTurnTextLength), TextRole.Caption1,
                    state.DraftTooLong ? AppTextTone.Danger : AppTextTone.Secondary),
            ],
        };
    }

    // Source CoachConversationList: the owner's conversations, pushed over the chat.
    private Scroll Conversations(NativeSamState state, AppStyle style)
    {
        var rows = new List<Element>
        {
            style.Button("native.sam.conversations.new", Text("Coach_NewConversation"),
                () => controller.SamDo((sam, token) => sam.NewConversationAsync(token)), fullWidth: true),
        };
        if (state.ConversationsLoading)
            rows.Add(new Progress("native.sam.conversations.loading") { Title = Text("Coach_ConversationsLoading") });
        if (state.ConversationsErrorKey is { } error)
            rows.Add(Notice(style, Text(error), "native.sam.conversations.error"));
        if (state.ConversationActionKey is { } outcome)
            rows.Add(Notice(style, Text(outcome), "native.sam.conversations.outcome"));
        if (state.ConversationDialog is { } dialog)
            rows.Add(ConversationDialog(state, style, dialog));
        var conversations = state.SafeConversations;
        if (conversations.IsEmpty && !state.ConversationsLoading && state.ConversationsErrorKey is null)
        {
            rows.Add(style.Text("native.sam.conversations.empty", Text("Coach_ConversationsEmpty"), TextRole.Body2,
                AppTextTone.Secondary));
            rows.Add(style.Text("native.sam.conversations.empty.hint", Text("Coach_ConversationsEmptyHint"),
                TextRole.Caption1, AppTextTone.Secondary));
        }
        var dateFormat = Text("Coach_ConversationDateFormat");
        for (var index = 0; index < conversations.Length; index++)
        {
            var row = conversations[index];
            var prefix = $"native.sam.conversation.{index}";
            var title = row.TitleUnreadable ? Text("Coach_ConversationUntitled") : row.Title;
            var detail = Format("Coach_ConversationUpdated",
                    DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc).ToLocalTime()
                        .ToString(dateFormat, CultureInfo.CurrentCulture))
                + " · " + Format("Coach_ConversationMessageCount", row.MessageCount)
                + (row.IsClosed ? " · " + Text("Coach_ConversationClosedBadge") : string.Empty);
            var id = row.Id;
            var enabled = !state.ConversationActionBusy;
            var open = new ActionButton(prefix)
            {
                Style = "plain",
                IsEnabled = enabled,
                FlexibleWidth = true,
                AccessibilityText = $"{title}, {detail}",
                AccessibilitySelected = row.IsSelected,
                Action = () => controller.SamDo((sam, token) => sam.OpenConversationAsync(id, token)),
                Children =
                [
                    new Surface(prefix + ".label")
                    {
                        Spacing = 2,
                        Alignment = "leading",
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children =
                        [
                            style.Text(prefix + ".title", title, TextRole.Body1Strong),
                            style.Text(prefix + ".detail", detail, TextRole.Caption1, AppTextTone.Secondary),
                        ],
                    },
                ],
            };
            var menu = new Menu(prefix + ".actions")
            {
                Title = $"{Text("Coach_ConversationActions")}, {title}",
                Symbol = "ellipsis.circle",
                IconOnly = true,
                IsEnabled = enabled,
                AccessibilityText = $"{Text("Coach_ConversationActions")}, {title}",
                Children =
                [
                    new ActionButton(prefix + ".rename")
                    {
                        Title = Text("Coach_ConversationRename"),
                        Action = () => controller.SamAct(sam =>
                            sam.BeginConversationDialog(NativeSamConversationDialogKind.Rename, id)),
                    },
                    row.IsClosed
                        ? new ActionButton(prefix + ".reopen")
                        {
                            Title = Text("Coach_ConversationReopen"),
                            Action = () => controller.SamDo((sam, token) => sam.ReopenConversationAsync(id, token)),
                        }
                        : new ActionButton(prefix + ".close")
                        {
                            Title = Text("Coach_ConversationClose"),
                            Action = () => controller.SamAct(sam =>
                                sam.BeginConversationDialog(NativeSamConversationDialogKind.Close, id)),
                        },
                    new ActionButton(prefix + ".delete")
                    {
                        Title = Text("Coach_ConversationDelete"),
                        Action = () => controller.SamAct(sam =>
                            sam.BeginConversationDialog(NativeSamConversationDialogKind.Delete, id)),
                    },
                ],
            };
            rows.Add(Box(prefix + ".card",
            [
                new Surface(prefix + ".line")
                {
                    Axis = "horizontal",
                    Spacing = 8,
                    FlexibleWidth = true,
                    Alignment = "center",
                    Children = [open, menu],
                },
            ], 10, bordered: true, 10, 10));
        }
        return new Scroll("native.sam.conversations.list")
        {
            Title = Text("Coach_Conversations"),
            TitleDisplayMode = "inline",
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            ScrollDismissesKeyboard = "interactively",
            Children =
            [
                new Surface("native.sam.conversations.content")
                {
                    Spacing = 8,
                    Alignment = "leading",
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    PaddingTop = 16,
                    PaddingBottom = 16,
                    PaddingLeading = 16,
                    PaddingTrailing = 16,
                    Children = [.. rows],
                },
            ],
        };
    }

    // Source SamView.ConversationDialog: the rename / close / delete step at the head of the shelf,
    // with its promise that Today's Plan and progress are untouched.
    private Surface ConversationDialog(NativeSamState state, AppStyle style, NativeSamConversationDialog dialog)
    {
        var rows = new List<Element>();
        var busy = state.ConversationActionBusy;
        Action confirm = () => controller.SamDo((sam, token) => sam.ConfirmConversationDialogAsync(token));
        Element confirmButton;
        switch (dialog.Kind)
        {
            case NativeSamConversationDialogKind.Rename:
                rows.Add(style.Text("native.sam.conversations.dialog.title", Text("Coach_ConversationRenameTitle"),
                    TextRole.Body1Strong, heading: true));
                rows.Add(style.InputBox("native.sam.conversations.rename.box", Field(
                    "native.sam.conversations.rename.field", Text("Coach_ConversationRenameLabel"), dialog.RenameText,
                    value => controller.SamAct(sam => sam.SetRenameText(value)))));
                confirmButton = style.Button("native.sam.conversations.dialog.confirm", Text("Coach_ConversationRenameSave"),
                    confirm, enabled: !busy && !string.IsNullOrWhiteSpace(dialog.RenameText)
                        && dialog.RenameText.Trim().Length <= MaxConversationTitleLength);
                break;
            case NativeSamConversationDialogKind.Close:
                rows.Add(style.Text("native.sam.conversations.dialog.title", Text("Coach_ConversationCloseTitle"),
                    TextRole.Body1Strong, heading: true));
                rows.Add(style.Text("native.sam.conversations.dialog.body", Text("Coach_ConversationCloseBody"),
                    TextRole.Body2));
                confirmButton = style.Button("native.sam.conversations.dialog.confirm", Text("Coach_ConversationClose"),
                    confirm, enabled: !busy);
                break;
            default:
                rows.Add(style.Text("native.sam.conversations.dialog.title", Text("Coach_ConversationDeleteTitle"),
                    TextRole.Body1Strong, heading: true));
                rows.Add(style.Text("native.sam.conversations.dialog.body", Text("Coach_ConversationDeleteBody"),
                    TextRole.Body2));
                rows.Add(style.Text("native.sam.conversations.dialog.impact", Text("Coach_ConversationDeleteImpact"),
                    TextRole.Caption1, AppTextTone.Secondary));
                confirmButton = style.Button("native.sam.conversations.dialog.confirm",
                    Text("Coach_ConversationDeleteConfirm"), confirm, AppButtonRole.Danger, enabled: !busy);
                break;
        }
        rows.Add(Row("native.sam.conversations.dialog.buttons",
            style.Button("native.sam.conversations.dialog.cancel", Text("Coach_Cancel"),
                () => controller.SamAct(sam => sam.CancelConversationDialog()), AppButtonRole.Secondary,
                enabled: !busy),
            confirmButton));
        return Box("native.sam.conversations.dialog", [.. rows], 12, spacing: 8);
    }
}
