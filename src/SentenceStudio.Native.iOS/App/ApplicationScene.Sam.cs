using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Features.Sam;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// Sam's SwiftUI presentation: one NavigationStack (chat, then the pushed
/// conversation shelf) shown either in a sheet over the tab shell (phone, or
/// narrower than 768 pt: 60% or full height) or in a trailing inspector column
/// beside it (iPad: 360 or 520 pt, the page stays usable, as the source's
/// non-modal overlay is). The stack moves between the two when the width crosses
/// the breakpoint, so chat, draft, and composer focus survive. The composer
/// nodes stay mounted while the stream re-renders, so typing keeps focus.
/// </summary>
internal sealed partial class ApplicationScene
{
    private SwiftView? _samPanelHost;
    private SwiftView? _samSheet;
    private SwiftView? _samSheetHolder;
    private SwiftView? _samInspectorHolder;
    private bool? _samInSheet;
    private SwiftView? _samStack;
    private SwiftView? _samPanelSlot;
    private SwiftView? _samStreamSlot;
    private SwiftView? _samConversationsSlot;
    private SwiftView? _samField;
    private SwiftView? _samSend;
    private SwiftView? _samCounter;
    private SwiftView[] _samHeader = [];
    private SwiftView? _samBell;
    private SwiftView? _samNoticesSlot;
    private bool _samNoticesPushed;
    private bool _samAloneRendered;
    private long _renderedNoticesVersion = -1;
    private SourceUiStyle? _renderedNoticesStyle;
    private SwiftView? _noticeToastLayer;
    private long _renderedNoticeToastId;
    private SourceUiStyle? _renderedNoticeToastStyle;
    private long _renderedSamVersion = -1;
    private long _renderedSamConversationsVersion = -1;
    private (NativeSamPanelSize Size, string Persona)? _renderedSamPanel;
    private NativeSamPanelSize? _renderedSamSize;
    private double _samDetent;
    private bool _samRenderedPresented;
    private bool _samComposerFocusPending;

    private readonly List<(object Owner, Func<IReadOnlyList<string>> Path, string Route, SwiftView Slot, Func<bool>? TabBarShown)> _samToolbars = [];

    /// <summary>
    /// Source MainLayout mounts Sam on every signed-in page. Wherever the tab bar shows, Sam
    /// is reached through his tab slot only (tab roots and the browse pages: History,
    /// Profile, Resources, Vocabulary, Recent lookups, Skills, Minimal Pairs). A screen that
    /// hides the tab bar (activities, the quiz, the word, skill and resource editors, the
    /// Minimal Pairs create page and session) gets the entry in its navigation bar instead,
    /// because it has no slot and a floating button would cover its answer and send bars.
    /// <paramref name="tabBarShown"/> drops the entry while such a screen shows the tab bar.
    /// </summary>
    /// <remarks>
    /// A facade toolbar's actions are fixed once it is built, so the entry lives in
    /// its own small toolbar host inside an empty top overlay layer (the overlay does
    /// not change the page's layout; SwiftUI collects toolbar items from the layer
    /// like any other descendant). <see cref="UpdateSamToolbars"/> adds that host when
    /// Sam becomes available for the owner and removes it when Sam is not, so a screen
    /// pushed before Sam's availability loads still gets the entry.
    /// </remarks>
    private SwiftView WithSamToolbar(SwiftView stack, string route, SwiftView page,
        Func<bool>? tabBarShown = null) =>
        WithSamToolbar(stack, () => stack.NavigationPath, route, page, tabBarShown);

    private SwiftView WithSamToolbar(ISceneNavigation navigation, string route, SwiftView page,
        Func<bool>? tabBarShown = null) =>
        WithSamToolbar(navigation, () => navigation.NavigationPath, route, page, tabBarShown);

    private SwiftView WithSamToolbar(object owner, Func<IReadOnlyList<string>> path, string route,
        SwiftView page, Func<bool>? tabBarShown)
    {
        _samToolbars.RemoveAll(entry => ReferenceEquals(entry.Owner, owner)
            && string.Equals(entry.Route, route, StringComparison.Ordinal));
        var slot = Views.VStack();
        slot.Spacing = 0;
        _samToolbars.Add((owner, path, route, slot, tabBarShown));
        return Views.Overlay(page, slot, SwiftOverlayEdge.Top);
    }

    /// <summary>
    /// Keeps each live screen's Sam entry in step with availability, the panel and
    /// the coach name. Runs after every push in the same update.
    /// </summary>
    private void UpdateSamToolbars()
    {
        _samToolbars.RemoveAll(entry => !entry.Path().Contains(entry.Route));
        var available = _app.IsSamAvailable;
        var enabled = _app.IsSamEntryEnabled;
        var unread = _app.NoticeUnread;
        var label = SamView.EntryLabel(_app.SamState, _app.Localize);
        foreach (var entry in _samToolbars)
        {
            var slot = entry.Slot;
            if (!available || entry.TabBarShown?.Invoke() == true)
            {
                if (slot.Children.Count > 0)
                    slot.RemoveAt(0);
                continue;
            }
            if (slot.Children.Count == 0)
                slot.Add(SamToolbarHost());
            var button = slot.Children[0].Children[1];
            if (button.IsEnabled != enabled)
                button.IsEnabled = enabled;
            // The unread notices, as on Sam's tab: the entry is the way to them on this screen.
            if (button.BadgeCount != unread)
                button.WithBadge(unread);
            // The entry is a titled Label: its title is what a long press and VoiceOver say.
            if (button.Children.FirstOrDefault(child => child.Kind == "label") is { } title)
            {
                if (title.Text != label)
                    title.Text = label;
            }
            else
                // Not a titled entry: name the button itself, as before.
                button.WithAccessibilityLabel(label);
        }
    }

    /// <summary>
    /// Sam's tab slot (search role, trailing on iOS 26) is shown to every signed-in owner and
    /// carries his name as its title (the same name as his panel). When the tap does not open
    /// Sam, the slot's alert gives the answer: not offered, offline, or not reachable.
    /// </summary>
    private void UpdateSamTab()
    {
        if (_samTab is null)
            return;
        var hidden = !_app.IsSamSlotShown;
        if (_samTab.IsTabHidden != hidden)
            _samTab.WithTabHidden(hidden);
        // Unread notices: the system's own badge on the slot.
        var unread = _app.NoticeUnread;
        if (_samTab.BadgeCount != unread)
            _samTab.WithBadge(unread);
        var persona = _app.SamState.PersonaCulture;
        if (!string.Equals(_renderedSamTabPersona, persona, StringComparison.Ordinal))
        {
            _samTab.Text = SamView.Title(_app.SamState, _app.Localize);
            _renderedSamTabPersona = persona;
        }
        if (_samUnavailableNotice is { } notice)
        {
            var presented = _app.IsSamUnavailableNoticePresented;
            if (notice.IsPresented == presented)
                return;
            // The alert presents once with its final text (a presented alert keeps its title).
            if (presented)
                notice.Text = _app.SamSlotNoticeText;
            notice.IsPresented = presented;
        }
    }

    private string? _renderedSamTabPersona;

    /// <summary>A zero-size view that carries only the Sam toolbar button.</summary>
    private SwiftView SamToolbarHost()
    {
        var button = SamView.ToolbarEntry(_app.SamState, _app.Localize, _app.SamActions.Open);
        button.IsEnabled = _app.IsSamEntryEnabled;
        return Views.Toolbar(Views.VStack(Views.Text(string.Empty)), button);
    }

    /// <summary>Wraps the tab shell in the Sam sheet and inspector. Called once per tab install.</summary>
    private SwiftView WrapWithSam(SwiftView tabs)
    {
        _samToolbars.Clear();
        _samPanelSlot = Views.VStack(Views.Text(_app.Localize("Common_Loading")));
        _samStack = Views.NavigationStack(_samPanelSlot, routes =>
        {
            if (routes.Count == 0 && _samConversationsSlot is not null)
            {
                _samConversationsSlot = null;
                _renderedSamConversationsVersion = -1;
                if (_app.SamState.ConversationsOpen)
                    _app.SamActions.ToggleConversations();
            }
            // Back from the notifications page pushed over the chat.
            if (routes.Count == 0 && _samNoticesPushed)
            {
                _samNoticesPushed = false;
                _samNoticesSlot = null;
                _renderedNoticesVersion = -1;
                _app.CloseNotices();
            }
        }).WithAccessibilityIdentifier("native.sam.panel");
        _samSheetHolder = Views.VStack().WithFlexibleWidth();
        _samInspectorHolder = Views.VStack().WithFlexibleWidth();
        _samDetent = SamDetent(_app.SamState.Size);
        _samSheet = Views.Sheet(tabs, _samSheetHolder, OnSamSheetDismissed)
            .WithSheetDetentFraction(_samDetent);
        _samPanelHost = Views.Inspector(_samSheet, _samInspectorHolder, _app.DismissSam);
        _samInSheet = null;
        PlaceSamStack();
        ApplySamSize(_app.SamState.Size);
        _renderedSamVersion = -1;
        _renderedSamPanel = null;
        return _samPanelHost;
    }

    /// <summary>Phones always, and anything narrower than 768 pt, present Sam as a sheet.</summary>
    private bool SamUsesSheet => NativeDeviceIdiom.IsPhone || _style.ViewportWidth < 768;

    /// <summary>As a sheet, compact is 60% of the screen and expanded the full height.</summary>
    private static double SamDetent(NativeSamPanelSize size) =>
        size == NativeSamPanelSize.Compact ? 0.6 : 1.0;

    /// <summary>
    /// Source panel sizes beside the page: compact 360 pt / expanded 520 pt wide
    /// (app.css .sam-panel--compact/--expanded). The sheet height is applied in UpdateSam.
    /// </summary>
    private void ApplySamSize(NativeSamPanelSize size)
    {
        var width = size == NativeSamPanelSize.Compact ? 360 : 520;
        _samPanelHost!.WithInspectorColumnWidth(width, min: width, max: width);
        _renderedSamSize = size;
    }

    /// <summary>
    /// Puts the Sam stack in the sheet or the inspector for the current width. The
    /// same nodes move, so the conversation, the draft, and the pushed shelf stay;
    /// a focused composer is focused again in its new place.
    /// </summary>
    private void PlaceSamStack()
    {
        var useSheet = SamUsesSheet;
        if (_samInSheet == useSheet)
            return;
        var focused = _samField?.FocusRequested == true;
        var from = _samInSheet switch
        {
            true => _samSheetHolder!,
            false => _samInspectorHolder!,
            null => null,
        };
        // Set first: the sheet reports a programmatic close as a dismissal too.
        _samInSheet = useSheet;
        if (useSheet && _samPanelHost!.IsPresented)
            _samPanelHost.IsPresented = false;
        else if (!useSheet && _samSheet!.IsPresented)
            _samSheet.IsPresented = false;
        from?.RemoveAt(0);
        (useSheet ? _samSheetHolder! : _samInspectorHolder!).Add(_samStack!);
        if (focused && _samField is { IsEnabled: true } field)
            field.FocusRequested = true;
    }

    /// <summary>
    /// Opening Sam moves the keyboard to his composer, as the source overlay does
    /// (SamOverlayHost.OpenPanelAsync ends by focusing the composer). Runs before the pages
    /// are drawn again in the update that first presents him: the field under him gives up
    /// its focus there (issue 262: typing went into the quiz answer under Sam), and the
    /// composer asks for it in <see cref="UpdateSam"/> as soon as it can take text.
    /// </summary>
    private void BeginSamFocusHandoff()
    {
        var presented = _app.IsSamPresented;
        if (presented && !_samRenderedPresented)
        {
            _samComposerFocusPending = true;
            _app.YieldInputFocusToSam();
        }
        else if (!presented)
            _samComposerFocusPending = false;
        _samRenderedPresented = presented;
    }

    /// <summary>Only a sheet the person closes, while Sam lives in it, closes Sam.</summary>
    private void OnSamSheetDismissed()
    {
        if (_samInSheet == true && _samSheet is { IsPresented: false })
            _app.DismissSam();
    }

    private SwiftView ActiveSamHost => _samInSheet == true ? _samSheet! : _samPanelHost!;

    private void UpdateSam()
    {
        if (_samPanelHost is null || _samPanelSlot is null || _samStack is null)
            return;
        _app.ReconcileNotices();
        UpdateSamTab();
        UpdateSamToolbars();
        _app.SetSamViewport(_style.ViewportWidth);
        var state = _app.SamState;
        var alone = _app.IsNoticesAlonePresented;
        var presented = _app.IsSamPresented || alone;
        PlaceSamStack();
        if (_renderedSamSize != state.Size)
            ApplySamSize(state.Size);
        var detent = SamDetent(state.Size);
        if (Math.Abs(_samDetent - detent) > 0.001)
        {
            _samDetent = detent;
            _samSheet!.WithSheetDetentFraction(detent);
        }
        var host = ActiveSamHost;
        if (!presented)
        {
            if (host.IsPresented)
                host.IsPresented = false;
            // The page pushed over the chat goes with the panel, so nothing stale is on the
            // stack when it next opens (as the chat, or as the notifications alone).
            if (_samNoticesPushed)
                PopNoticesPage();
            return;
        }
        if (alone)
        {
            UpdateNoticesAlone();
            if (!host.IsPresented)
                host.IsPresented = true;
            return;
        }
        if (_samAloneRendered)
        {
            // Sam himself opens after the notifications stood alone: his chat is built again.
            _samAloneRendered = false;
            _samNoticesSlot = null;
            _renderedSamPanel = null;
        }

        var persona = SamView.Persona(state);
        var panelKey = (state.Size, persona);
        if (_renderedSamPanel != panelKey || _samField is null)
        {
            Replace(_samPanelSlot, BuildSamPanel(state, persona));
            _renderedSamPanel = panelKey;
            _renderedSamVersion = state.Version;
        }
        else if (_renderedSamVersion != state.Version)
        {
            Replace(_samStreamSlot!, _app.RenderSamStream(_style));
            _renderedSamVersion = state.Version;
        }
        foreach (var action in _samHeader)
        {
            // The bell, like Close, works while Sam is answering: a notice does not wait for him.
            var enabled = !state.Busy || action.AccessibilityIdentifier is "native.sam.close"
                or NoticesView.BellId;
            if (action.IsEnabled != enabled)
                action.IsEnabled = enabled;
        }
        UpdateSamBell();
        SamView.UpdateComposer(state, _samField!, _samSend!, _samCounter!, _app.Localize);
        // The composer cannot take text until the conversation is loaded; the request waits for it.
        // Nor under the notifications page: the keyboard would cover its cards.
        if (_samComposerFocusPending && !state.ConversationsOpen && !_app.IsNoticesPushed
            && _samField is { IsEnabled: true } composer)
        {
            _samComposerFocusPending = false;
            composer.FocusRequested = true;
        }

        if (state.ConversationsOpen && _samConversationsSlot is null
            && _samStack.NavigationPath.Count == 0)
        {
            _samConversationsSlot = Views.VStack(_app.RenderSamConversations(_style))
                .WithNavigationTitle(_app.Localize("Coach_Conversations"))
                .WithInlineNavigationTitle();
            _renderedSamConversationsVersion = state.Version;
            _samStack.Push("sam-conversations", _samConversationsSlot);
        }
        else if (!state.ConversationsOpen && _samConversationsSlot is not null
            && _samStack.NavigationPath.Count > 0)
        {
            _samStack.Pop();
            _samConversationsSlot = null;
            _renderedSamConversationsVersion = -1;
        }
        else if (_samConversationsSlot is not null
            && _renderedSamConversationsVersion != state.Version)
        {
            Replace(_samConversationsSlot, _app.RenderSamConversations(_style));
            _renderedSamConversationsVersion = state.Version;
        }

        UpdateNoticesPushed();
        if (!host.IsPresented)
            host.IsPresented = true;
    }

    /// <summary>The bell's count and its accessible name, changed in place.</summary>
    private void UpdateSamBell()
    {
        if (_samBell is not { } bell)
            return;
        var unread = _app.NoticeUnread;
        if (bell.BadgeCount != unread)
            bell.WithBadge(unread);
        var label = NoticesView.BellLabel(unread, _app.Localize);
        if (bell.Children.FirstOrDefault(child => child.Kind == "label") is { } title
            && title.Text != label)
            title.Text = label;
    }

    /// <summary>
    /// The notifications page over the chat, opened from the bell and left with Back, as the
    /// conversation shelf is. It waits while the shelf is the pushed page.
    /// </summary>
    private void UpdateNoticesPushed()
    {
        var open = _app.IsNoticesPushed;
        if (open && !_samNoticesPushed && _samStack!.NavigationPath.Count == 0)
        {
            _samNoticesSlot = Views.VStack(_app.RenderNotices(_style))
                .WithNavigationTitle(_app.Localize("NativeNotice_Title"))
                .WithInlineNavigationTitle();
            _renderedNoticesVersion = _app.NoticesVersion;
            _renderedNoticesStyle = _style;
            _samNoticesPushed = true;
            _samStack.Push("sam-notifications", _samNoticesSlot);
            _app.OnNoticesPageShown();
        }
        else if (!open && _samNoticesPushed)
            PopNoticesPage();
        else if (_samNoticesPushed && _samNoticesSlot is not null
            && (_renderedNoticesVersion != _app.NoticesVersion
                || !ReferenceEquals(_renderedNoticesStyle, _style)))
        {
            Replace(_samNoticesSlot, _app.RenderNotices(_style));
            _renderedNoticesVersion = _app.NoticesVersion;
            _renderedNoticesStyle = _style;
        }
    }

    /// <summary>Takes the pushed notifications page off Sam's stack (the flags first: the pop reports back).</summary>
    private void PopNoticesPage()
    {
        _samNoticesPushed = false;
        _samNoticesSlot = null;
        _renderedNoticesVersion = -1;
        if (_samStack!.NavigationPath.Count > 0)
            _samStack.Pop();
    }

    /// <summary>
    /// Sam cannot be reached and there are notifications: they are the panel's only page, with
    /// Close in its bar (Captain, 2026-11-30). The chat is not built behind it.
    /// </summary>
    private void UpdateNoticesAlone()
    {
        if (!_samAloneRendered || _samNoticesSlot is null)
        {
            // A page left on the stack by Sam's last session (the conversation shelf) would
            // cover this one. Forgotten first: the pop reports back.
            _samConversationsSlot = null;
            _renderedSamConversationsVersion = -1;
            while (_samStack!.NavigationPath.Count > 0)
                _samStack.Pop();
            _samNoticesSlot = Views.VStack(_app.RenderNotices(_style)).WithFlexibleWidth();
            var close = Views.Button(Views.Label(_app.Localize("Coach_PanelClose"), "xmark"),
                    _app.NoticeActions.Close)
                .WithAccessibilityIdentifier("native.notices.close");
            Replace(_samPanelSlot!, Views.Toolbar(_style.Page(_samNoticesSlot), close)
                .WithNavigationTitle(_app.Localize("NativeNotice_Title"))
                .WithInlineNavigationTitle());
            _samAloneRendered = true;
            _samNoticesPushed = false;
            // The chat's nodes went with the panel's content.
            _renderedSamPanel = null;
            _samStreamSlot = null;
            _samField = null;
            _samSend = null;
            _samCounter = null;
            _samHeader = [];
            _samBell = null;
            _app.OnNoticesPageShown();
        }
        else if (_renderedNoticesVersion != _app.NoticesVersion
            || !ReferenceEquals(_renderedNoticesStyle, _style))
            Replace(_samNoticesSlot, _app.RenderNotices(_style));
        else
            return;
        _renderedNoticesVersion = _app.NoticesVersion;
        _renderedNoticesStyle = _style;
    }

    /// <summary>
    /// The toast over the tab shell for a notice that just began; tapping it opens the
    /// notifications. Sam's panel covers it, and there the bell's count says the same.
    /// </summary>
    private void UpdateNoticeToast()
    {
        if (_noticeToastLayer is not { } layer)
            return;
        var toast = _app.NoticeToast;
        var id = toast?.Id ?? 0;
        if (id == _renderedNoticeToastId
            && (toast is null || ReferenceEquals(_renderedNoticeToastStyle, _style)))
            return;
        ClearToastLayer(layer);
        _renderedNoticeToastId = id;
        _renderedNoticeToastStyle = _style;
        if (toast is null)
            return;
        var gutter = SourceUiLayout.PageGutter(_style.ViewportWidth);
        // On iPad the tab bar floats at the top of the shell: the toast sits under it, not
        // over the tabs (and Sam's count). On a phone the tab bar is at the bottom.
        var top = NativeDeviceIdiom.IsPhone ? 8 : 72;
        layer.Add(Views.VStack(_style.MessageToast(toast, _app.LocalizedText,
                    _app.DismissNoticeToast, _app.OpenNoticesFromToast))
            .WithFlexibleWidth()
            .WithPadding(top, gutter, 0, gutter));
    }

    private SwiftView BuildSamPanel(NativeSamState state, string persona)
    {
        _samStreamSlot = Views.VStack(_app.RenderSamStream(_style)).WithFlexibleWidth();
        var composer = SamView.Composer(_style, state, persona, _app.Localize, _app.SamActions,
            out var field, out var send, out var counter);
        _samField = field;
        _samSend = send;
        _samCounter = counter;
        // The bell first: on a narrow bar the last buttons move into the More menu.
        _samBell = NoticesView.Bell(_app.NoticeUnread, _app.Localize, _app.NoticeActions.Toggle);
        _samHeader = [_samBell, .. SamView.HeaderActions(state, _app.Localize, _app.SamActions)];
        var body = Views.BottomInset(_style.Page(Views.Scroll(_samStreamSlot).WithScrollAnchoredToBottom()),
            composer);
        return Views.Toolbar(_style.Page(body), _samHeader)
            .WithNavigationTitle(SamView.Title(state, _app.Localize))
            .WithInlineNavigationTitle();
    }

    private void DropSamReferences()
    {
        _samToolbars.Clear();
        _samPanelHost = null;
        _samSheet = null;
        _samSheetHolder = null;
        _samInspectorHolder = null;
        _samInSheet = null;
        _samStack = null;
        _samPanelSlot = null;
        _samStreamSlot = null;
        _samConversationsSlot = null;
        _samField = null;
        _samSend = null;
        _samCounter = null;
        _samHeader = [];
        _samBell = null;
        _samNoticesSlot = null;
        _samNoticesPushed = false;
        _samAloneRendered = false;
        _renderedNoticesVersion = -1;
        _renderedNoticesStyle = null;
        _noticeToastLayer = null;
        _renderedNoticeToastId = 0;
        _renderedNoticeToastStyle = null;
        _renderedSamPanel = null;
        _renderedSamSize = null;
        _renderedSamVersion = -1;
        _renderedSamConversationsVersion = -1;
        _samRenderedPresented = false;
        _samComposerFocusPending = false;
    }
}
