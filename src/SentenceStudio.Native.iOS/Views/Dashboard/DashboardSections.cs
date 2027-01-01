using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

// Today's plan on the Study page. Texts and IDs match the old head's TodaysPlanView and
// PlanCardView.
internal static class DashboardSections
{
    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>
    /// The Study page: source DashboardView draws the plan as cards in a scroll view on the
    /// page colour, not as a grouped list. The page ID is the source's NativeAccess.Plan.
    /// </summary>
    internal static Element Page(AppController controller, string title, StudyMountainComponent mountain)
    {
        // A foldable iPhone partly folded: the system puts the two halves of the page on the two
        // sides of the hinge, each scrolling on its own.
        if (controller.IsHingePartlyOpen && !controller.Dashboard.IsNewUser)
            return Halves(controller, title, mountain);
        return Whole(controller, title, mountain);
    }

    private static Element Halves(AppController controller, string title, StudyMountainComponent mountain)
    {
        var style = controller.PageStyle;
        var (focus, activities) = StudyBoardComponent.Halves(controller, mountain);
        return new ArrangementView(NativeAccess.Plan + ".halves")
        {
            Style = "split",
            Children =
            [
                mountain.Measured(Half(NativeAccess.Plan, style.IsPhoneOnItsSide ? string.Empty : title, focus, style), "page")
                    .SplitArrangementLayoutRatio(0.5),
                Half(NativeAccess.Plan + ".second", string.Empty, [activities], style),
            ],
        }.Background(AppColors.Page.ToColor());
    }

    private static Scroll Half(string key, string title, IEnumerable<Element> items, AppStyle style) => new(key)
    {
        TitleDisplayMode = "inline",
        Title = title,
        Spacing = LayoutMetrics.PageGap,
        Padding = LayoutMetrics.PhoneGutter,
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        Children = [.. items],
    };

    private static Element Whole(AppController controller, string title, StudyMountainComponent mountain) => mountain.Measured(new Scroll(NativeAccess.Plan)
    {
        TitleDisplayMode = "inline",
        // A phone on its side is short: without a title the bar takes no room (its buttons are
        // at the side there), and the page starts at the top.
        Title = controller.PageStyle.IsPhoneOnItsSide ? string.Empty : title,
        Spacing = LayoutMetrics.PageGap,
        Padding = LayoutMetrics.PageGutter(controller.PageStyle.ViewportWidth),
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        Children = [.. Create(controller, mountain)],
    }, "page");

    private static IEnumerable<Element> Create(AppController controller, StudyMountainComponent mountain)
    {
        var state = controller.Dashboard;
        var style = controller.PageStyle;
        var busy = controller.IsBusy;
        if (state.IsNewUser)
        {
            foreach (var section in Welcome(controller, busy))
                yield return section;
            yield break;
        }
        // The Study screen (Study dashboard redesign): header, focus column and the
        // Activities card. A plan that is loading, empty or failed shows in the Guided card.
        foreach (var element in StudyBoardComponent.Sections(controller, mountain))
            yield return element;
    }

    // Source DashboardWelcomeView: the two choices as cards, for a new learner and for a
    // language the learner has nothing in yet (the text then names the language).
    private static IEnumerable<Element> Welcome(AppController controller, bool busy)
    {
        var style = controller.PageStyle;
        var state = controller.Dashboard;
        var starterBusy = controller.DashboardStarterBusy;
        // The language switch stays in reach: a language chosen by mistake can be left, and
        // another added.
        if (state.StudyLanguages.Length > 1 || !state.AddableLanguages.IsDefaultOrEmpty)
            yield return new Surface("native.dashboard.newuser.language")
            {
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Alignment = "leading",
                Children = [StudyBoardComponent.Language(controller, style, state)],
            };
        var intro = new List<Element>
        {
            AppStyle.Glyph("native.dashboard.newuser.symbol", "translate", imageScale: AppStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.title", NativeStudyStart.Title(state, Text), TextRole.Title1,
                heading: true),
            style.Text("native.dashboard.newuser.description", NativeStudyStart.Description(state, Text),
                TextRole.Body1, AppTextTone.Secondary),
        };
        if (controller.DashboardStarterErrorKey is { } error)
            intro.Add(style.Alert("native.dashboard.newuser.error", Text(error), NativeMessageKind.Error, compact: true));
        // The language could not be changed: the switch is in this view too.
        else if (controller.GuidedLaunchErrorKey is { } switchError)
            intro.Add(style.Alert("native.dashboard.newuser.error", Text(switchError), NativeMessageKind.Error, compact: true));
        yield return new Surface("native.dashboard.newuser")
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = "center",
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [.. intro],
        };
        yield return style.Card("native.dashboard.newuser.starter.card",
        [
            AppStyle.Glyph("native.dashboard.newuser.starter.symbol", "paperplane.fill",
                imageScale: AppStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.starter.title", Text("Dashboard_QuickStart"), TextRole.Title3,
                heading: true),
            style.Text("native.dashboard.newuser.starter.description", Text("NativeDashboard_QuickStartDescription"),
                TextRole.Small, AppTextTone.Secondary),
            style.Button("native.dashboard.newuser.starter",
                Text(starterBusy ? "Dashboard_SettingUp" : "Dashboard_CreateStarterResource"),
                controller.CreateDashboardStarter, enabled: !busy && !starterBusy, fullWidth: true),
        ], padding: LayoutMetrics.LargeCardInset);
        yield return style.Card("native.dashboard.newuser.add.card",
        [
            AppStyle.Glyph("native.dashboard.newuser.add.symbol", "square.and.pencil",
                imageScale: AppStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.add.title", Text("Dashboard_CreateYourOwn"), TextRole.Title3,
                heading: true),
            style.Text("native.dashboard.newuser.add.description", Text("Dashboard_CreateYourOwnDescription"),
                TextRole.Small, AppTextTone.Secondary),
            style.Button("native.dashboard.newuser.add", Text("Dashboard_AddAResource"),
                controller.OpenResourceCreateFromStudy, AppButtonRole.Secondary,
                enabled: !busy && !starterBusy, fullWidth: true),
        ], padding: LayoutMetrics.LargeCardInset);
    }

    internal static string PlanErrorText(string? errorKey)
    {
        var key = errorKey ?? NativeText.PlanError;
        return key == NativeText.PlanError
            ? Format(key, Text(NativeText.UnexpectedError))
            : Text(key);
    }
}
