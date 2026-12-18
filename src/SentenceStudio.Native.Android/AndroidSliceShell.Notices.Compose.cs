using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Compose for Sam's system notices (iOS NoticesComponent): the bell in Sam's header, the
/// notifications page (each notice a card with what it means and its buttons), the page alone
/// in a sheet when Sam cannot be reached, the unread badge on Sam's entries, and the snackbar
/// that announces a notice that just began. Automation IDs are the iOS head's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    internal const string NoticesBellTag = "native.sam.notifications";
    internal const string NoticesPageTag = "native.notices.list";

    /// <summary>One row of the notifications page; keyed so the list keeps its place.</summary>
    private sealed record NoticeRow(string Key, Func<ComposableNode> Draw);

    /// <summary>
    /// <paramref name="icon"/> with the unread count in a Material badge (none at 0), and the
    /// count said by TalkBack as the entry's state.
    /// </summary>
    private static ComposableNode WithNoticeBadge(ComposableNode icon, int unread)
    {
        if (unread <= 0)
            return icon;
        return new BadgedBox
        {
            Badge = new Badge { new Text(unread.ToString(CultureInfo.CurrentCulture)) },
            Content = icon,
        };
    }

    /// <summary>What TalkBack says after an entry's name while something is unread; null at 0.</summary>
    private string? NoticeUnreadState(int unread) =>
        unread > 0 ? NoticeRules.BellLabel(unread, Localize) : null;

    /// <summary>The bell, first in Sam's header: its name carries the unread count.</summary>
    private ComposableNode NoticesBell(AndroidVisualPalette palette)
    {
        var unread = NoticeUnread;
        var label = NoticeRules.BellLabel(unread, Localize);
        var button = new IconButton(ToggleNotices, enabled: true)
        {
            Modifier = Modifier.TestTag(NoticesBellTag)
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        button.Add(WithNoticeBadge(new Icon(Icons.Default.Notifications, null)
        {
            Modifier = Modifier.Size(24),
            Tint = palette.Text,
        }, unread));
        return button;
    }

    /// <summary>Sam's header while the page is open: Back to the chat, the title and Close.</summary>
    private ComposableNode NoticesPanelHeader(AndroidVisualPalette palette) =>
        new Row(Arrangement.SpacedBy(2), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(horizontal: 8, vertical: 4).TestTag("native.sam.header"),
            SamIcon(Icons.AutoMirrored.Default.ArrowBack, Localize("Common_Back"),
                "native.notices.back", CloseNotices, true, palette),
            Heading(Localize("NativeNotice_Title"), palette, 20,
                Modifier.Weight(1f).Padding(horizontal: 8).Semantics(semantics => semantics.Heading())),
            SamIcon(Icons.Default.Close, Localize("Coach_PanelClose"), "native.sam.close", CloseSam,
                true, palette),
        };

    /// <summary>
    /// iOS NoticesParts.Page: the reason Sam is not there, the empty line, then "Needs attention"
    /// and "Earlier", padded 16 with 10 between rows, in a lazy list.
    /// </summary>
    private ComposableNode NoticesPage(AndroidVisualPalette palette, Modifier modifier)
    {
        var rows = new List<NoticeRow>();
        if (NoticesAloneReason is { Length: > 0 } reason)
            rows.Add(new("reason", () => MessageBlock(reason, NativeMessageKind.Info, palette,
                "native.notices.sam-unavailable", compact: true)));
        var notices = NoticeState;
        if (notices.NeedsAttention.IsEmpty && notices.Earlier.IsEmpty)
            rows.Add(new("empty", () => Body(Localize("NativeNotice_Empty"), palette, secondary: true,
                modifier: Modifier.TestTag("native.notices.empty"))));
        if (!notices.NeedsAttention.IsEmpty)
        {
            rows.Add(new("attention", () => NoticesHeading(Localize("NativeNotice_NeedsAttention"),
                "native.notices.attention", palette)));
            foreach (var notice in notices.NeedsAttention)
                rows.Add(new("notice." + notice.Key, () => NoticeCard(notice, palette)));
        }
        if (!notices.Earlier.IsEmpty)
        {
            rows.Add(new("earlier", () => NoticesHeading(Localize("NativeNotice_Earlier"),
                "native.notices.earlier", palette)));
            foreach (var notice in notices.Earlier)
                rows.Add(new("notice." + notice.Key, () => NoticeCard(notice, palette)));
        }
        return new LazyColumn<NoticeRow>(rows, row => row.Draw())
        {
            Key = row => row.Key,
            VerticalArrangement = Arrangement.SpacedBy(10),
            ContentPadding = new PaddingValues(AndroidVisualTheme.PagePadding),
            Modifier = modifier.TestTag(NoticesPageTag),
        };
    }

    private static ComposableNode NoticesHeading(string title, string tag, AndroidVisualPalette palette)
    {
        var heading = Body(title, palette, secondary: true,
            modifier: Modifier.TestTag(tag).Semantics(semantics => semantics.Heading()));
        heading.FontSize = new Sp(AndroidVisualTheme.CaptionSize + 1);
        return heading;
    }

    /// <summary>
    /// iOS NoticesParts.Card: an icon whose spoken name is the notice's state, the title, when it
    /// happened, the body, and Sync now on an active sync notice with its failure above it.
    /// </summary>
    private ComposableNode NoticeCard(NativeNotice notice, AndroidVisualPalette palette)
    {
        var id = "native.notice." + notice.Key;
        var when = NativeNoticeFormat.When(notice.At, DateTimeOffset.Now, CultureInfo.CurrentCulture);
        var stateLabel = Localize(notice.Active ? "NativeNotice_NeedsAttention" : "NativeNotice_Earlier");
        var icon = notice.Kind switch
        {
            NativeNoticeKind.Sync => new Icon(notice.Active ? Resource.Drawable.ic_cloud_off
                : Resource.Drawable.ic_cloud_done, stateLabel),
            NativeNoticeKind.Problem => new Icon(Icons.Default.Warning, stateLabel),
            _ => new Icon(Icons.Default.Notifications, stateLabel),
        };
        icon.Modifier = Modifier.Size(20).TestTag(id + ".symbol");
        icon.Tint = palette.Text;
        var title = Strong(NoticeText(notice.TitleKey, notice.Argument), palette);
        title.Modifier = Modifier.TestTag(id + ".title").Semantics(semantics => semantics.Heading());
        var lines = new List<ComposableNode>
        {
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(id + ".head"),
                icon,
                new Box { Modifier.Weight(1f), title },
                Caption(when, palette, id + ".when"),
            },
        };
        if (notice.BodyKey is { } bodyKey)
            lines.Add(Body(NoticeText(bodyKey, notice.Argument), palette,
                modifier: Modifier.TestTag(id + ".body")));
        if (notice.Active && notice.Actions.Contains(NativeNoticeAction.SyncNow))
        {
            var busy = _noticeSyncBusy;
            // Only a failure is said here: a sync that worked resolves the notice, and the card
            // itself moves to Earlier as "Synced".
            if (_noticeSyncResultKey is { } resultKey && !busy)
                lines.Add(MessageBlock(Localize(resultKey), NativeMessageKind.Info, palette,
                    id + ".sync.result", compact: true));
            lines.Add(Action(Localize(busy ? "NativeNotice_Syncing" : "NativeNotice_SyncNow"),
                id + ".sync", RunNoticeSync, enabled: !busy, primary: false, fillWidth: false));
        }
        return SamCard(palette, id, SamCardStyle.Info, lines, spacing: 10);
    }

    private static string NoticeText(string key, string? argument)
    {
        var template = Localize(key);
        return argument is null ? template : string.Format(CultureInfo.CurrentCulture, template, argument);
    }

    /// <summary>
    /// iOS NoticesAloneComponent: Sam cannot be reached and there are notices, so they are a sheet
    /// of their own with the reason first and Close in the header.
    /// </summary>
    private ComposableNode RenderNoticesAlone(AndroidVisualPalette palette)
    {
        var panel = new Column
        {
            Modifier.FillMaxWidth().FillMaxHeight(AndroidSamProjection.CompactHeightFraction)
                .TestTag("native.notices.alone"),
            new Row(Arrangement.SpacedBy(2), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().Padding(horizontal: 8, vertical: 4),
                Heading(Localize("NativeNotice_Title"), palette, 20,
                    Modifier.Weight(1f).Padding(horizontal: 8).Semantics(semantics => semantics.Heading())),
                SamIcon(Icons.Default.Close, Localize("Coach_PanelClose"), "native.notices.close",
                    CloseNotices, true, palette),
            },
            new HorizontalDivider { Color = palette.Border },
            NoticesPage(palette, Modifier.FillMaxWidth().Weight(1f)),
        };
        var sheet = new ModalBottomSheet(onDismissRequest: CloseNotices)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.notices.sheet")),
        };
        sheet.Add(panel);
        return sheet;
    }

    /// <summary>
    /// iOS UpdateNoticeToast: the snackbar for a notice that just began, over the shell's bottom
    /// edge (above the tab bar), with View, which opens the notifications. The shared scheduler
    /// takes it away after about three seconds; the SnackbarHost is a polite live region.
    /// </summary>
    private ComposableNode WithNoticeToast(IComposer composer, ComposableNode screen)
    {
        var host = composer.Remember(() => new SnackbarHostState());
        var toast = NoticeToast;
        var text = toast?.Format(Localize);
        var view = Localize("NativeNotice_View");
        composer.Effect(toast?.Id ?? 0L, async token =>
        {
            if (toast is null || text is null)
                return;
            try
            {
                var result = await host.ShowSnackbarAsync(text, actionLabel: view, withDismissAction: true,
                    duration: SnackbarDuration.Indefinite, cancellationToken: token);
                if (result == SnackbarResult.ActionPerformed)
                    Publish(OpenNoticesFromToast);
                else
                    Publish(() => DismissNoticeToast(toast.Id));
            }
            catch (OperationCanceledException)
            {
            }
        });
        return new Box
        {
            Modifier.FillMaxSize(),
            screen,
            new SnackbarHost(host)
            {
                Modifier = Modifier.Align(Alignment.BottomCenter)
                    .Padding(AndroidVisualTheme.PagePadding)
                    .TestTag("native.notices.toast"),
            },
        };
    }
}
