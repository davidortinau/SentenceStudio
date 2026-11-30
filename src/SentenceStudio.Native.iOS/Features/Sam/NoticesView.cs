using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.Notices;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.Features.Sam;

/// <summary>What the notifications page can do. Close leaves the page (Back, or the panel's Close).</summary>
internal sealed record NoticeActions(Action Toggle, Action Close, Action SyncNow);

/// <summary>
/// What the notifications page draws besides the notices themselves: the Sync now button's
/// progress and its last result, and the line shown when the page stands alone because Sam
/// cannot be reached.
/// </summary>
internal sealed record NoticesPageState(
    NativeNoticeState Notices,
    bool SyncBusy,
    string? SyncResultKey,
    bool SyncResultOk,
    string? SamUnavailableText);

/// <summary>
/// System notices inside Sam (Captain, 2026-11-30: a bell in Sam's header opens them; each is
/// a card with what it means and its buttons always visible). Opened from the bell it is a
/// page pushed over the chat; when Sam cannot be reached it is the panel's only page.
/// </summary>
internal static class NoticesView
{
    internal const string BellId = "native.sam.notifications";
    internal const string PageId = "native.notices.list";

    /// <summary>The bell's accessible name, with the count when something is unread.</summary>
    internal static string BellLabel(int unread, Func<string, string> text) => unread > 0
        ? string.Format(CultureInfo.CurrentCulture, text("NativeNotice_BellLabelUnread"), unread)
        : text("NativeNotice_Title");

    /// <summary>The header button. First in the header, so it is the last to leave it for the More menu.</summary>
    internal static SwiftView Bell(int unread, Func<string, string> text, Action open) =>
        Views.Button(Views.Label(BellLabel(unread, text), "bell"), open)
            .WithBadge(unread)
            .WithAccessibilityIdentifier(BellId);

    internal static SwiftView Page(SourceUiStyle style, NoticesPageState state,
        Func<string, string> text, NoticeActions actions)
    {
        var rows = new List<SwiftView>();
        if (!string.IsNullOrWhiteSpace(state.SamUnavailableText))
            rows.Add(style.InfoAlert(style.Text(Views.Text(state.SamUnavailableText), SourceTextRole.Body2),
                    compact: true)
                .WithAccessibilityIdentifier("native.notices.sam-unavailable"));

        var notices = state.Notices;
        if (notices.NeedsAttention.IsEmpty && notices.Earlier.IsEmpty)
            rows.Add(style.Text(Views.Text(text("NativeNotice_Empty")), SourceTextRole.Body2,
                    SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.notices.empty"));

        if (!notices.NeedsAttention.IsEmpty)
        {
            rows.Add(Heading(style, text("NativeNotice_NeedsAttention"), "native.notices.attention"));
            foreach (var notice in notices.NeedsAttention)
                rows.Add(Card(style, notice, state, text, actions));
        }
        if (!notices.Earlier.IsEmpty)
        {
            rows.Add(Heading(style, text("NativeNotice_Earlier"), "native.notices.earlier"));
            foreach (var notice in notices.Earlier)
                rows.Add(Card(style, notice, state, text, actions));
        }

        var stack = Views.VStack(rows.ToArray()).WithFlexibleWidth();
        stack.Spacing = 10;
        return style.Page(Views.Scroll(stack.WithPadding(16)))
            .WithAccessibilityIdentifier(PageId);
    }

    private static SwiftView Heading(SourceUiStyle style, string title, string id) =>
        style.Text(Views.Text(title), SourceTextRole.Caption1, SourceTextTone.Secondary,
                sourceHeading: true)
            .WithAccessibilityIdentifier(id);

    private static SwiftView Card(SourceUiStyle style, NativeNotice notice, NoticesPageState state,
        Func<string, string> text, NoticeActions actions)
    {
        var title = Format(text, notice.TitleKey, notice.Argument);
        var when = NativeNoticeFormat.When(notice.At, DateTimeOffset.Now, CultureInfo.CurrentCulture);
        // A plain symbol in the text's own colour: a coloured filled one beside a title reads
        // as an emoji (Captain, pull request 238). Its spoken name is the notice's state, so
        // the state is never told by the symbol alone.
        var head = Views.HStack(
            Views.Image(Symbol(notice)).WithFixedSymbolSize(20)
                .WithAccessibilityLabel(text(notice.Active
                    ? "NativeNotice_NeedsAttention" : "NativeNotice_Earlier")),
            style.Text(Views.Text(title), SourceTextRole.Body1Strong, sourceHeading: true)
                .WithFlexibleWidth(),
            style.Text(Views.Text(when), SourceTextRole.Caption1, SourceTextTone.Secondary));
        head.Spacing = 8;
        var lines = new List<SwiftView> { head };
        if (notice.BodyKey is { } bodyKey)
            lines.Add(style.Text(Views.Text(Format(text, bodyKey, notice.Argument)), SourceTextRole.Body2));

        var id = "native.notice." + notice.Key;
        if (notice.Active && notice.Actions.Contains(NativeNoticeAction.SyncNow))
        {
            if (state.SyncResultKey is { } resultKey && !state.SyncBusy)
                lines.Add((state.SyncResultOk
                        ? style.Alert(style.Text(Views.Text(text(resultKey)), SourceTextRole.Body2),
                            success: true, compact: true)
                        : style.InfoAlert(style.Text(Views.Text(text(resultKey)), SourceTextRole.Body2),
                            compact: true))
                    .WithAccessibilityIdentifier(id + ".sync.result"));
            var sync = state.SyncBusy
                ? style.PrimaryButton(text("NativeNotice_Syncing"), () => { })
                : style.PrimaryButton(text("NativeNotice_SyncNow"), actions.SyncNow);
            sync.IsEnabled = !state.SyncBusy;
            lines.Add(sync.WithAccessibilityIdentifier(id + ".sync"));
        }

        var card = Views.VStack(lines.ToArray()).WithFlexibleWidth();
        card.Spacing = 10;
        return style.BorderedCard(card.WithPadding(14))
            .WithAccessibilityIdentifier(id);
    }

    private static string Symbol(NativeNotice notice) => notice.Kind switch
    {
        NativeNoticeKind.Sync => notice.Active ? "icloud.slash" : "checkmark.icloud",
        NativeNoticeKind.Feedback => "text.bubble",
        NativeNoticeKind.Update => "arrow.up.circle",
        NativeNoticeKind.Session => "person.crop.circle.badge.exclamationmark",
        _ => "bell"
    };

    private static string Format(Func<string, string> text, string key, string? argument)
    {
        var template = text(key);
        return argument is null ? template
            : string.Format(CultureInfo.CurrentCulture, template, argument);
    }
}
