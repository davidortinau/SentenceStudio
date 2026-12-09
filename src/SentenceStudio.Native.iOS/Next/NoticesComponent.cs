using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.Next;

// Source NoticesView: system notices inside Sam. Each notice is a card with what it means and its
// buttons always visible. Opened from the bell it is a page pushed over the chat
// (SamComponent's path); when Sam cannot be reached it is the panel's only page
// (NoticesAloneComponent). Texts and automation IDs match the old head.
internal static class NextNotices
{
    internal const string BellId = "native.sam.notifications";
    internal const string PageId = "native.notices.list";

    private static string Text(string key) => NextApplicationController.Text(key);

    // Source NoticesView: style.InfoAlert(Body2 text, compact: true) with the ID on the alert, which
    // the text carries (NoticesView.cs:49-51, :109-111). The panel has no element of its own.
    private static Surface InfoAlert(NextStyle style, string key, string message) =>
        style.AlertPanel(key + ".alert", [style.Text(key, message, SourceTextRole.Body2,
            color: style.AlertColors(NativeMessageKind.Info).Text)], NativeMessageKind.Info, compact: true);

    // Source NoticesView.Page: the reason Sam is not there, the empty line, then "Needs
    // attention" and "Earlier", in a scroll padded 16 with 10 between rows.
    internal static Scroll Page(NextApplicationController controller, NextStyle style)
    {
        var rows = new List<Element>();
        if (controller.NoticesAloneReason is { Length: > 0 } reason)
            rows.Add(InfoAlert(style, "native.notices.sam-unavailable", reason));

        var notices = controller.NoticeState;
        if (notices.NeedsAttention.IsEmpty && notices.Earlier.IsEmpty)
            rows.Add(style.Text("native.notices.empty", Text("NativeNotice_Empty"), SourceTextRole.Body2,
                NextTextTone.Secondary));
        if (!notices.NeedsAttention.IsEmpty)
        {
            rows.Add(Heading(style, Text("NativeNotice_NeedsAttention"), "native.notices.attention"));
            foreach (var notice in notices.NeedsAttention)
                rows.Add(Card(controller, style, notice));
        }
        if (!notices.Earlier.IsEmpty)
        {
            rows.Add(Heading(style, Text("NativeNotice_Earlier"), "native.notices.earlier"));
            foreach (var notice in notices.Earlier)
                rows.Add(Card(controller, style, notice));
        }

        return new Scroll(PageId)
        {
            Title = Text("NativeNotice_Title"),
            TitleDisplayMode = "inline",
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface(PageId + ".content")
                {
                    Spacing = 10,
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

    private static StyledText Heading(NextStyle style, string title, string id) =>
        style.Text(id, title, SourceTextRole.Caption1, NextTextTone.Secondary, heading: true);

    // Source NoticesView.Card: a plain symbol in the text's colour whose spoken name is the
    // notice's state, the title, when it happened, the body, and Sync now on an active sync notice.
    private static Surface Card(NextApplicationController controller, NextStyle style, NativeNotice notice)
    {
        var id = "native.notice." + notice.Key;
        var when = NativeNoticeFormat.When(notice.At, DateTimeOffset.Now, CultureInfo.CurrentCulture);
        var lines = new List<Element>
        {
            new Surface(id + ".head")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children =
                [
                    new Symbol(id + ".symbol")
                    {
                        Name = Symbol(notice),
                        Size = 20,
                        ColorLight = AppColors.Text.Light,
                        ColorDark = AppColors.Text.Dark,
                        AccessibilityText = Text(notice.Active ? "NativeNotice_NeedsAttention" : "NativeNotice_Earlier"),
                    },
                    new Surface(id + ".title.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Alignment = "leading",
                        Children =
                        [
                            style.Text(id + ".title", Format(notice.TitleKey, notice.Argument),
                                SourceTextRole.Body1Strong, heading: true),
                        ],
                    },
                    style.Text(id + ".when", when, SourceTextRole.Caption1, NextTextTone.Secondary),
                ],
            },
        };
        if (notice.BodyKey is { } bodyKey)
            lines.Add(style.Text(id + ".body", Format(bodyKey, notice.Argument), SourceTextRole.Body2));

        if (notice.Active && notice.Actions.Contains(NativeNoticeAction.SyncNow))
        {
            var busy = controller.NoticeSyncBusy;
            // Only a failure is said here: a sync that worked resolves the notice, and the card
            // itself moves to Earlier as "Synced".
            if (controller.NoticeSyncResultKey is { } resultKey && !busy)
                lines.Add(InfoAlert(style, id + ".sync.result", Text(resultKey)));
            lines.Add(style.Button(id + ".sync", Text(busy ? "NativeNotice_Syncing" : "NativeNotice_SyncNow"),
                controller.RunNoticeSync, enabled: !busy));
        }

        return style.Card(id, [.. lines], spacing: 10, bordered: true, padding: 14);
    }

    private static string Symbol(NativeNotice notice) => notice.Kind switch
    {
        NativeNoticeKind.Sync => notice.Active ? "icloud.slash" : "checkmark.icloud",
        NativeNoticeKind.Problem => "exclamationmark.triangle",
        _ => "bell",
    };

    private static string Format(string key, string? argument)
    {
        var template = Text(key);
        return argument is null ? template : string.Format(CultureInfo.CurrentCulture, template, argument);
    }
}

// Source ApplicationScene.Sam UpdateNoticesAlone: Sam cannot be reached and there are notices,
// so they are his panel's only page, with Close in its bar and the inline title.
internal sealed class NoticesAloneComponent(NextApplicationController controller) : Component
{
    protected override Element Body() => new NavigationStack("native.notices.alone")
    {
        Children =
        [
            new Toolbar("native.notices.alone.toolbar")
            {
                Children =
                [
                    NextNotices.Page(controller, controller.Style),
                    new ToolbarItem("native.notices.close.item")
                    {
                        Placement = "primaryAction",
                        Children =
                        [
                            new ActionButton("native.notices.close")
                            {
                                Title = NextApplicationController.Text("Coach_PanelClose"),
                                Symbol = "xmark",
                                Action = controller.CloseNotices,
                            },
                        ],
                    },
                ],
            },
        ],
    };
}
