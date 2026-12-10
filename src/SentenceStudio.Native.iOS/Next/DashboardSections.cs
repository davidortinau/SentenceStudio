using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Next;

// Today's plan on the Study page. Texts and IDs match the old head's TodaysPlanView and
// PlanCardView.
internal static class DashboardSections
{
    private static string Text(string key) => NextApplicationController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>
    /// The Study page: source DashboardView draws the plan as cards in a scroll view on the
    /// page colour, not as a grouped list. The page ID is the source's NativeAccess.Plan.
    /// </summary>
    internal static Scroll Page(NextApplicationController controller, string title) => new(NativeAccess.Plan)
    {
        TitleDisplayMode = "inline",
        Title = title,
        Spacing = SourceUiLayout.PageGap,
        Padding = SourceUiLayout.PageGutter(controller.Style.ViewportWidth),
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        Children = [.. Create(controller)],
    };

    private static IEnumerable<Element> Create(NextApplicationController controller)
    {
        var state = controller.Dashboard;
        var style = controller.Style;
        var busy = controller.IsBusy;
        if (state.IsNewUser)
        {
            foreach (var section in Welcome(controller, busy))
                yield return section;
            yield break;
        }
        // Source DashboardView.cs:33-40: the greeting is on a tablet width (768 pt and wider)
        // only, as a Title1 heading. The owner's profile name covers the first render.
        var name = state.ProfileName ?? controller.ProfileSummary?.Name;
        if (style.ViewportWidth >= SourceUiLayout.DesktopWidth && !string.IsNullOrWhiteSpace(name))
            yield return style.Text("native.dashboard.welcome", Format("Dashboard_WelcomeGreeting", name),
                SourceTextRole.Title1, heading: true);
        // Source Index.razor:105-117: every returning-learner Dashboard shows the mode switch.
        yield return DashboardChooseOwn.ModeSwitch(controller);
        if (state.Mode == NativeDashboardMode.ChooseOwn && NativeDashboardPresenter.ShowsChooseOwn(state))
        {
            foreach (var element in DashboardChooseOwn.ChooseOwn(controller))
                yield return element;
        }
        else
        {
            foreach (var element in Phase(controller, state, busy))
                yield return element;
            // Source TodaysPlanView.cs:31-38: a pending sync shows only its card.
            if (state.Phase == NativePhase.PendingSync)
                yield break;
        }
        // Source DashboardView.cs:68-76: the statistics, then the busy indicator.
        foreach (var element in DashboardStatistics.Sections(controller))
            yield return element;
        if (busy)
        {
            yield return new Progress("native.dashboard.busy.spinner") { Title = string.Empty,
                AccessibilityText = Text("Common_Loading") };
            yield return style.Text("native.dashboard.busy", Text("Common_Loading"), SourceTextRole.Body2,
                NextTextTone.Secondary);
        }
    }

    private static IEnumerable<Element> Phase(NextApplicationController controller, NativeDashboardState state,
        bool busy)
    {
        var style = controller.Style;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                yield return new Progress("native.dashboard.loading.spinner") { Title = string.Empty,
                    AccessibilityText = Text("Common_Loading") };
                yield return style.Text("native.dashboard.status", Text("Common_Loading"), SourceTextRole.Body1,
                    NextTextTone.Secondary);
                break;
            case NativePhase.PendingSync:
                yield return style.Card("native.dashboard.sync.pending",
                [
                    style.Text("native.dashboard.sync.pending.text", Text("Native_SyncPending"),
                        SourceTextRole.Title3, heading: true),
                    style.Button("native.dashboard.sync.retry", Text(NativeText.Retry), controller.GeneratePlan,
                        NextButtonRole.Secondary, !busy),
                ], padding: SourceUiLayout.LargeCardInset);
                break;
            case NativePhase.Empty:
                yield return style.Card("native.plan.empty",
                [
                    style.Text("native.dashboard.status.text", Text(state.ErrorKey ?? NativeText.NoPlan),
                        SourceTextRole.Body1),
                    style.Button("native.dashboard.generate", Text("Dashboard_GeneratePlan"), controller.GeneratePlan,
                        enabled: !busy),
                ], padding: SourceUiLayout.LargeCardInset);
                break;
            case NativePhase.Ready:
                foreach (var element in Plan(state, controller, busy))
                    yield return element;
                break;
            default:
                yield return style.Alert("native.dashboard.status", PlanErrorText(state.ErrorKey),
                    NativeMessageKind.Error);
                if (state.Phase == NativePhase.Error)
                    yield return style.Button("native.dashboard.retry", Text(NativeText.Retry),
                        state.Mode == NativeDashboardMode.ChooseOwn ? controller.RetryChooseOwn : controller.GeneratePlan,
                        enabled: !busy);
                break;
        }
    }

    private static IEnumerable<Element> Plan(
        NativeDashboardState state, NextApplicationController controller, bool busy)
    {
        var style = controller.Style;
        // Source TodaysPlanView: the yellow streak badge, then the best streak.
        if (state.CurrentStreak > 0)
        {
            var streak = new List<Element>
            {
                new Surface("native.plan.streak.badge")
                {
                    PaddingTop = 4,
                    PaddingBottom = 4,
                    PaddingLeading = 8,
                    PaddingTrailing = 8,
                    CornerRadius = style.Appearance.BootstrapRadius,
                    FillLight = "#FFC233",
                    FillDark = "#FFC233",
                    Children = [style.Text("native.plan.streak", Format("Dashboard_DayStreak", state.CurrentStreak),
                        SourceTextRole.Badge, color: new("#212529", "#212529"))],
                },
            };
            if (state.LongestStreak > state.CurrentStreak)
                streak.Add(style.Text("native.plan.best-streak", Format("Dashboard_BestStreak", state.LongestStreak),
                    SourceTextRole.Small, NextTextTone.Secondary));
            yield return new Surface("native.plan.streak.row")
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap,
                Children = [.. streak],
            };
        }
        yield return style.Card("native.plan.progress",
        [
            style.Text("native.plan.progress.title", Text("Dashboard_TodaysProgress"), SourceTextRole.Body1Strong),
            style.Text("native.plan.progress.count", Format("Dashboard_ProgressCounts", state.CompletedCount,
                state.TotalCount, state.MinutesSpent, state.EstimatedTotalMinutes), SourceTextRole.Small,
                NextTextTone.Secondary),
            // Source TodaysPlanView.cs:94-96: an 8 pt completion bar on the progress track.
            NextStyle.Bar("native.plan.progress.track",
                Math.Clamp(state.CompletedCount, 0, Math.Max(1, state.TotalCount)),
                Math.Max(1, state.TotalCount), 8, completion: true, Text("Dashboard_TodaysProgress")),
        ]);
        if (DashboardChooseOwn.Insight(controller) is { } insight)
            yield return insight;
        // A refused card says so above the cards, which stay on screen.
        if (state.RefusedCard is { } refused)
            yield return style.Alert("native.dashboard.card-refused",
                Format(NativeText.CardRefused, refused.TitleKey is { } refusedKey ? Text(refusedKey) : refused.Title),
                NativeMessageKind.Warning);

        foreach (var card in state.Cards.IsDefault ? [] : state.Cards)
        {
            var name = card.TitleKey is { } key ? Text(key) : card.Title;
            var minutes = card.MinutesSpent > 0
                ? Format("Dashboard_SpentOfEstimate", card.MinutesSpent, card.EstimatedMinutes)
                : Format("Dashboard_EstimateMinutes", card.EstimatedMinutes);
            var metadata = card.ResourceTitle is { Length: > 0 }
                ? $"{card.ResourceTitle} \u00b7 {minutes}" : minutes;
            if (card.VocabDueCount > 0)
                metadata += " \u00b7 " + Format("Dashboard_VocabDueCount", card.VocabDueCount.Value);
            yield return PlanCard(style, card, name, metadata, minutes,
                () => controller.OpenPlanCard(card.Id),
                !busy && (card.Activity == PlanActivityType.VocabularyReview
                    || NextActivities.Supports(card.Activity)));
        }
    }

    // Source DashboardWelcomeView: the new learner's two choices as cards.
    private static IEnumerable<Element> Welcome(NextApplicationController controller, bool busy)
    {
        var style = controller.Style;
        var starterBusy = controller.DashboardStarterBusy;
        var intro = new List<Element>
        {
            NextStyle.Glyph("native.dashboard.newuser.symbol", "translate", imageScale: NextStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.title", Text("Dashboard_NewUserTitle"), SourceTextRole.Title1,
                heading: true),
            style.Text("native.dashboard.newuser.description", Text("Dashboard_NewUserDescription"),
                SourceTextRole.Body1, NextTextTone.Secondary),
        };
        if (controller.DashboardStarterErrorKey is { } error)
            intro.Add(style.Alert("native.dashboard.newuser.error", Text(error), NativeMessageKind.Error, compact: true));
        yield return new Surface("native.dashboard.newuser")
        {
            Spacing = SourceUiLayout.ItemGap,
            Alignment = "center",
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [.. intro],
        };
        yield return style.Card("native.dashboard.newuser.starter.card",
        [
            NextStyle.Glyph("native.dashboard.newuser.starter.symbol", "paperplane.fill",
                imageScale: NextStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.starter.title", Text("Dashboard_QuickStart"), SourceTextRole.Title3,
                heading: true),
            style.Text("native.dashboard.newuser.starter.description", Text("NativeDashboard_QuickStartDescription"),
                SourceTextRole.Small, NextTextTone.Secondary),
            style.Button("native.dashboard.newuser.starter",
                Text(starterBusy ? "Dashboard_SettingUp" : "Dashboard_CreateStarterResource"),
                controller.CreateDashboardStarter, enabled: !busy && !starterBusy, fullWidth: true),
        ], padding: SourceUiLayout.LargeCardInset);
        yield return style.Card("native.dashboard.newuser.add.card",
        [
            NextStyle.Glyph("native.dashboard.newuser.add.symbol", "square.and.pencil",
                imageScale: NextStyle.SourceImageScale),
            style.Text("native.dashboard.newuser.add.title", Text("Dashboard_CreateYourOwn"), SourceTextRole.Title3,
                heading: true),
            style.Text("native.dashboard.newuser.add.description", Text("Dashboard_CreateYourOwnDescription"),
                SourceTextRole.Small, NextTextTone.Secondary),
            style.Button("native.dashboard.newuser.add", Text("Dashboard_AddAResource"),
                controller.OpenResourceCreateFromStudy, NextButtonRole.Secondary,
                enabled: !busy && !starterBusy, fullWidth: true),
        ], padding: SourceUiLayout.LargeCardInset);
    }

    internal static string PlanErrorText(string? errorKey)
    {
        var key = errorKey ?? NativeText.PlanError;
        return key == NativeText.PlanError
            ? Format(key, Text(NativeText.UnexpectedError))
            : Text(key);
    }

    private static string ActivitySymbol(PlanActivityType activity) => activity switch
    {
        PlanActivityType.VocabularyReview => "checklist",
        PlanActivityType.Reading => "book",
        PlanActivityType.Listening => "headphones",
        PlanActivityType.Shadowing => "waveform",
        PlanActivityType.Cloze => "puzzlepiece",
        PlanActivityType.Translation => "character.book.closed",
        PlanActivityType.Writing => "square.and.pencil",
        PlanActivityType.SceneDescription => "photo",
        PlanActivityType.Conversation => "bubble.left.and.bubble.right",
        PlanActivityType.VocabularyGame => "square.grid.3x3",
        PlanActivityType.VideoWatching => "play.circle",
        PlanActivityType.NumberDrill => "number",
        _ => "circle",
    };

    // Source PlanCardView: a card button with the tinted activity symbol, the name over the
    // metadata, and a chevron; a completed card has a green check, "completed", its title struck
    // through, and the card at 0.75 opacity (source PlanCardView.cs:36,80).
    private static ActionButton PlanCard(NextStyle style, NativePlanCard card, string name, string metadata,
        string minutes, Action action, bool enabled)
    {
        var id = $"{NativeAccess.PlanCard}.{card.Id}";
        var lines = new List<Element>
        {
            style.Text(id + ".title", name, SourceTextRole.Body1Strong,
                card.IsCompleted ? NextTextTone.Secondary : NextTextTone.Body,
                strikethrough: card.IsCompleted),
            style.Text(id + ".metadata", metadata, SourceTextRole.Small, NextTextTone.Secondary),
        };
        // Source PlanCardView.cs:42-49: a started card shows its minutes on a 4 pt bar.
        if (card.MinutesSpent > 0 && !card.IsCompleted)
            lines.Add(NextStyle.Bar($"native.plan.card.progress.{card.Id}",
                Math.Min(card.MinutesSpent, Math.Max(1, card.EstimatedMinutes)),
                Math.Max(1, card.EstimatedMinutes), 4, completion: false, minutes));
        if (card.IsCompleted)
            lines.Add(style.Text(id + ".completed", Text("PlanSummary_Completed"), SourceTextRole.Small,
                NextTextTone.Success));
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = enabled,
            DisabledOpacity = 0.5,
            // Source PlanCardView: one spoken name, "title. metadata[. completed]".
            AccessibilityText = NativeDashboardCardAccessibility.Label(name, metadata,
                card.IsCompleted ? Text("PlanSummary_Completed") : null),
            Action = action,
            Children =
            [
                new Surface(id + ".content")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.PageGap,
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    MinHeight = SourceUiLayout.MinimumTouchHeight,
                    PaddingTop = SourceUiLayout.CardInset,
                    PaddingBottom = SourceUiLayout.CardInset,
                    PaddingLeading = SourceUiLayout.CardInset,
                    PaddingTrailing = SourceUiLayout.CardInset,
                    CornerRadius = 16,
                    FillLight = AppColors.Card.Light,
                    FillDark = AppColors.Card.Dark,
                    Opacity = card.IsCompleted ? 0.75 : 1,
                    Children =
                    [
                        NextStyle.Glyph(id + ".symbol", card.IsCompleted ? "checkmark.circle.fill"
                            : ActivitySymbol(card.Activity), card.IsCompleted ? AppColors.Success : AppColors.Primary,
                            size: 22),
                        new Surface(id + ".lines")
                        {
                            Spacing = SourceUiLayout.ItemGap,
                            FlexibleWidth = true,
                            FrameAlignment = "leading",
                            Children = [.. lines],
                        },
                        NextStyle.Glyph($"native.plan.card.chevron.{card.Id}", "chevron.right", AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                    ],
                },
            ],
        };
    }
}
