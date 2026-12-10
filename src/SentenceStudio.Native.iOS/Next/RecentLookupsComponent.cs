using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.Features.Lookups;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Source RecentLookupsView (decision 4 B), pushed from the Vocabulary list: the learner's lookups
/// newest first in cards, each with an "Add to vocabulary" menu of the learner's resources in that
/// language.
/// </summary>
internal sealed class RecentLookupsComponent(NextApplicationController controller) : Component
{
    private static string Text(string key) => NextApplicationController.Text(key);

    protected override Element Body()
    {
        var style = controller.Style;
        var state = controller.RecentLookups?.State ?? RecentLookupsState.Closed;
        var content = new List<Element>();
        if (state.Notice is { IsError: true } error)
            content.Add(style.InlineMessage(RecentLookupsAccess.Notice, error.Format(Text), error.Kind, Text,
                compact: true));
        // Source RecentLookupsView: a success or info notice is the toast drawn as the page's first item,
        // with no timer.
        else if (state.Notice is { } notice)
            content.Add(style.InlineToast(RecentLookupsAccess.Notice, notice,
                () => controller.DismissRecentLookupsNotice(notice.Id)));
        switch (state.Phase)
        {
            case RecentLookupsPhase.Blocked:
                content.Add(style.Alert(RecentLookupsAccess.Status, Text("Vocabulary_NoActiveProfile"),
                    NativeMessageKind.Error));
                break;
            case RecentLookupsPhase.LoadError:
                content.Add(style.Alert(RecentLookupsAccess.Status, Text("Lookups_LoadFailed"),
                    NativeMessageKind.Error));
                content.Add(style.Button(RecentLookupsAccess.Retry, Text("Common_Retry"),
                    controller.ReloadRecentLookups, NextButtonRole.Secondary));
                break;
            case RecentLookupsPhase.Empty:
                content.Add(new Surface(RecentLookupsAccess.Status)
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    PaddingTop = 48,
                    PaddingBottom = 48,
                    PaddingLeading = 48,
                    PaddingTrailing = 48,
                    Children = [style.Text(RecentLookupsAccess.Status + ".text", Text("Lookups_Empty"),
                        SourceTextRole.Body1, NextTextTone.Secondary)],
                });
                break;
            case RecentLookupsPhase.Ready:
                content.Add(new Surface(RecentLookupsAccess.List)
                {
                    Spacing = SourceUiLayout.ItemGap,
                    FlexibleWidth = true,
                    Children = [.. state.Rows.Select(row => Row(row, state.AddingId, style))],
                });
                break;
            default:
                content.Add(new Progress(RecentLookupsAccess.Status) { Title = string.Empty, AccessibilityText = Text("Common_Loading") });
                break;
        }
        return new Scroll(RecentLookupsAccess.Page)
        {
            Title = Text("Lookups_Title"),
            TitleDisplayMode = "inline",
            Spacing = SourceUiLayout.PageGap,
            Padding = SourceUiLayout.PageGutter(style.ViewportWidth),
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            // The released Scroll stacked its rows in a LazyVStack.
            Lazy = true,
            // Source toast announcement, posted one time per success or info notice (review-be736ea5-2 M1).
            // The page is on screen before the notice; the runtime posts on a change of the request.
            Announcement = state.Notice is { IsError: false } spoken ? NextStyle.ToastAnnouncement(spoken) : string.Empty,
            AnnouncementRequest = state.Notice is { IsError: false } shown ? shown.Id : 0,
            Children = [.. content],
        };
    }

    private Surface Row(RecentLookupRow row, string? addingId, NextStyle style)
    {
        var id = RecentLookupsAccess.Row(row);
        var source = RecentLookupsCoordinator.SourceLine(row, Text, CultureInfo.CurrentUICulture,
            TimeZoneInfo.Local);
        var summary = new Surface(id + ".summary")
        {
            Spacing = 4,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children =
            [
                style.Text(id + ".text", row.Text, SourceTextRole.Title3, heading: true),
                style.Text(id + ".translation", row.Translation, SourceTextRole.Body2, NextTextTone.Secondary),
                style.Text(id + ".source", source, SourceTextRole.Small, NextTextTone.Secondary),
            ],
        };
        return style.Card(id, [summary, AddMenu(row, addingId, style)], spacing: SourceUiLayout.ItemGap,
            padding: SourceUiLayout.CardInset);
    }

    private Element AddMenu(RecentLookupRow row, string? addingId, NextStyle style)
    {
        if (row.Destinations.Count == 0)
            return style.Text(RecentLookupsAccess.Add(row), Text("Lookups_NoResource"), SourceTextRole.Small,
                NextTextTone.Secondary);
        // The facade's Menu holds one button per destination resource and nothing else.
        Element menu = new Menu(RecentLookupsAccess.Add(row))
        {
            Title = Text("Lookups_AddToVocabulary"),
            Symbol = addingId == row.Id ? "hourglass" : "plus.circle",
            IsEnabled = addingId is null,
            AccessibilityText = string.Format(CultureInfo.CurrentCulture, Text("Lookups_AddToVocabularyFor"),
                row.Text),
            Children =
            [
                .. row.Destinations.Select(destination =>
                    new ActionButton(RecentLookupsAccess.Destination(row, destination))
                    {
                        Title = destination.Title,
                        Action = () => controller.AddRecentLookup(row.Id, destination.ResourceId),
                    }),
            ],
        };
        // Source AddMenu: .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight). The released HStack face
        // (spacing 6, full width) needs Menu.Label, which arrives with runtime R4 (KD-LK-1).
        return menu.Frame(minHeight: SourceUiLayout.MinimumTouchHeight);
    }
}
