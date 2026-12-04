using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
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

    internal static IEnumerable<Section> Create(NextApplicationController controller)
    {
        var state = controller.Dashboard;
        var busy = controller.IsBusy;
        if (state.IsNewUser)
        {
            foreach (var section in Welcome(controller, busy))
                yield return section;
            yield break;
        }
        if (state.ProfileName is { Length: > 0 } name)
            yield return new Section("native.dashboard.header")
            {
                Children = [new Text("native.dashboard.welcome")
                {
                    Value = Format("Dashboard_WelcomeGreeting", name)
                }],
            };
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                yield return new Section("native.dashboard.status")
                {
                    Children = [new Progress("native.dashboard.loading.spinner")
                    {
                        Title = Text("Common_Loading")
                    }],
                };
                break;
            case NativePhase.PendingSync:
                yield return new Section("native.dashboard.sync.pending")
                {
                    Children =
                    [
                        new Text("native.dashboard.sync.pending.text") { Value = Text("Native_SyncPending") },
                        Button("native.dashboard.sync.retry", Text(NativeText.Retry),
                            "arrow.clockwise", controller.GeneratePlan, !busy),
                    ],
                };
                break;
            case NativePhase.Empty:
                yield return new Section("native.plan.empty")
                {
                    Children =
                    [
                        new Text("native.dashboard.status.text") { Value = Text(state.ErrorKey ?? NativeText.NoPlan) },
                        Button("native.dashboard.generate", Text("Dashboard_GeneratePlan"),
                            "wand.and.stars", controller.GeneratePlan, !busy),
                    ],
                };
                break;
            case NativePhase.Ready:
                foreach (var section in Plan(state, controller, busy))
                    yield return section;
                break;
            default:
                yield return new Section("native.dashboard.status")
                {
                    Children =
                    [
                        new Text("native.dashboard.status.text")
                        {
                            Value = PlanErrorText(state.ErrorKey)
                        },
                        Button("native.dashboard.retry", Text(NativeText.Retry),
                            "arrow.clockwise", controller.GeneratePlan, !busy),
                    ],
                };
                break;
        }
    }

    private static IEnumerable<Section> Plan(
        NativeDashboardState state, NextApplicationController controller, bool busy)
    {
        var summary = new List<Element>
        {
            new Text("native.plan.streak") { Value = Format("Dashboard_DayStreak", state.CurrentStreak) },
        };
        if (state.LongestStreak > state.CurrentStreak)
            summary.Add(new Caption("native.plan.best-streak")
            {
                Value = Format("Dashboard_BestStreak", state.LongestStreak)
            });
        summary.Add(new Progress("native.plan.progress.bar")
        {
            Title = Text("Dashboard_TodaysProgress"),
            Value = state.CompletedCount,
            Total = Math.Max(1, state.TotalCount),
        });
        summary.Add(new Caption("native.plan.progress.count")
        {
            Value = Format("Dashboard_ProgressCounts", state.CompletedCount, state.TotalCount,
                state.MinutesSpent, state.EstimatedTotalMinutes)
        });
        yield return new Section("native.plan.progress") { Children = [.. summary] };

        var cards = new List<Element>();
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
            if (card.IsCompleted)
                metadata += " \u00b7 " + Text("PlanSummary_Completed");
            // Waits for slices 4-8: the other activities open once their pages exist.
            cards.Add(PlanCard(controller.Style, $"{NativeAccess.PlanCard}.{card.Id}", name, metadata,
                card.IsCompleted ? "checkmark.circle.fill" : ActivitySymbol(card.Activity),
                () => controller.OpenPlanCard(card.Id),
                !busy && (card.Activity == PlanActivityType.VocabularyReview
                    || NextActivities.Supports(card.Activity))));
        }
        yield return new Section("native.plan.cards")
        {
            Title = Text(NativeText.Today),
            Children = [.. cards],
        };
    }

    // Source DashboardWelcomeView: the new learner's two choices.
    private static IEnumerable<Section> Welcome(NextApplicationController controller, bool busy)
    {
        var starterBusy = controller.DashboardStarterBusy;
        var intro = new List<Element>
        {
            new Symbol("native.dashboard.newuser.symbol") { Name = "translate" },
            new Text("native.dashboard.newuser.title") { Value = Text("Dashboard_NewUserTitle") },
            new Caption("native.dashboard.newuser.description") { Value = Text("Dashboard_NewUserDescription") },
        };
        if (controller.DashboardStarterErrorKey is { } error)
            intro.Add(new Text("native.dashboard.newuser.error") { Value = Text(error) });
        yield return new Section("native.dashboard.newuser") { Children = [.. intro] };
        yield return new Section("native.dashboard.newuser.starter.card")
        {
            Title = Text("Dashboard_QuickStart"),
            Children =
            [
                new Caption("native.dashboard.newuser.starter.description")
                {
                    Value = Text("NativeDashboard_QuickStartDescription")
                },
                Button("native.dashboard.newuser.starter",
                    Text(starterBusy ? "Dashboard_SettingUp" : "Dashboard_CreateStarterResource"),
                    "paperplane.fill", controller.CreateDashboardStarter, !busy && !starterBusy),
            ],
        };
        yield return new Section("native.dashboard.newuser.add.card")
        {
            Title = Text("Dashboard_CreateYourOwn"),
            Children =
            [
                new Caption("native.dashboard.newuser.add.description")
                {
                    Value = Text("Dashboard_CreateYourOwnDescription")
                },
                // Waits for slice 3 (Resources): Add a resource opens the resource editor.
                Button("native.dashboard.newuser.add", Text("Dashboard_AddAResource"),
                    "square.and.pencil", static () => { }, false),
            ],
        };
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

    // Source PlanCardView: the activity symbol beside its name over the metadata line.
    private static Button PlanCard(NextStyle style, string id, string name, string metadata,
        string symbol, Action action, bool enabled) => new(id)
    {
        IsEnabled = enabled,
        Action = action,
        Children =
        [
            new HStack(id + ".content")
            {
                Children =
                [
                    new Symbol(id + ".symbol") { Name = symbol },
                    new VStack(id + ".lines")
                    {
                        Children =
                        [
                            style.Text(id + ".title", name, SourceTextRole.Body1Strong),
                            style.Text(id + ".metadata", metadata, SourceTextRole.Caption1,
                                NextTextTone.Secondary),
                        ],
                    },
                    new Spacer(id + ".gap"),
                ],
            },
        ],
    };

    private static ActionButton Button(string id, string title, string symbol, Action action,
        bool enabled) => new(id)
    {
        Title = title,
        Symbol = symbol,
        IsEnabled = enabled,
        Action = action,
    };
}
