using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.Features.ActivityLog;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Source ActivityLogView and ApplicationScene.ActivityLog: the practice log pushed on the Study
/// stack, with Refresh and the category filter menu in its toolbar.
/// </summary>
internal sealed class ActivityLogComponent(NextApplicationController controller) : Component
{
    private const string Prefix = "native.activity-log";

    private static string Text(string key) => NextApplicationController.Text(key);

    protected override Element Body()
    {
        var state = controller.ActivityLogState;
        var style = controller.Style;
        var page = new Scroll(Prefix + ".screen")
        {
            Title = Text("ActivityLog_Title"),
            TitleDisplayMode = "inline",
            TabBarHidden = false,
            Spacing = SourceUiLayout.PageGap,
            Padding = SourceUiLayout.PageGutter(style.ViewportWidth),
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            // The released Scroll stacked its rows in a LazyVStack.
            Lazy = true,
            Children = [.. Content(state, style)],
        };
        return new Toolbar(Prefix + ".toolbar")
        {
            Children =
            [
                page,
                new ToolbarItem(Prefix + ".toolbar.refresh")
                {
                    Placement = "primaryAction",
                    Children =
                    [
                        new ActionButton(Prefix + ".refresh")
                        {
                            Title = Text("Common_Refresh"),
                            Symbol = "arrow.clockwise",
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            IsEnabled = state.Phase is not (ActivityLogPhase.Loading or ActivityLogPhase.Blocked),
                            Action = controller.RefreshActivityLog,
                        },
                    ],
                },
                new ToolbarItem(Prefix + ".toolbar.filters")
                {
                    Placement = "primaryAction",
                    Children = [Filters(state)],
                },
            ],
        };
    }

    private Menu Filters(ActivityLogState state)
    {
        var options = new (string Id, string Label, ActivityCategory? Filter)[]
        {
            ("all", "ActivityLog_AllActivities", null),
            ("input", "ActivityLog_InputOnly", ActivityCategory.Input),
            ("output", "ActivityLog_OutputOnly", ActivityCategory.Output),
        };
        // Source: a titled "More" label; the toolbar shows the symbol, a long press its name.
        // Waits for Next runtime: a Menu label colour (source draws the ellipsis in the
        // secondary text colour; Next draws it in the tint).
        return new Menu(Prefix + ".filters")
        {
            Title = Text("More"),
            Symbol = "ellipsis",
            IconOnly = true,
            AccessibilityText = Text("More"),
            IsEnabled = state.Phase != ActivityLogPhase.Blocked,
            Children =
            [
                .. options.Select(option => new ActionButton($"{Prefix}.filter.{option.Id}")
                {
                    Title = Text(option.Label),
                    Symbol = option.Filter == state.Filter ? "checkmark.circle.fill" : "circle",
                    AccessibilityText = Text(option.Label),
                    AccessibilitySelected = option.Filter == state.Filter,
                    Action = () => controller.FilterActivityLog(option.Filter),
                }),
            ],
        };
    }

    private IEnumerable<Element> Content(ActivityLogState state, NextStyle style)
    {
        if (state.Phase == ActivityLogPhase.Blocked)
            yield return style.Alert(Prefix + ".blocked", Text("NativeActivityLog_OwnerUnavailable"),
                NativeMessageKind.Error);
        else if (state.Phase == ActivityLogPhase.LoadError)
            yield return style.Alert(Prefix + ".error", Text("NativeActivityLog_LoadError"),
                NativeMessageKind.Error);
        else if (state.Phase == ActivityLogPhase.Loading && state.Weeks.Count == 0)
            yield return new Progress(Prefix + ".loading") { Title = string.Empty, AccessibilityText = Text("Common_Loading") };
        else if (state.Weeks.Count == 0 && !state.HasMore)
            yield return new Surface(Prefix + ".empty")
            {
                Spacing = SourceUiLayout.FormGap,
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                PaddingTop = 48,
                PaddingBottom = 48,
                PaddingLeading = 48,
                PaddingTrailing = 48,
                Children =
                [
                    NextStyle.Glyph(Prefix + ".empty.icon", "calendar.badge.exclamationmark", AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                    style.Text(Prefix + ".empty.text", Text("ActivityLog_EmptyState"), SourceTextRole.Body1,
                        NextTextTone.Secondary),
                ],
            };
        else
        {
            yield return Legend(style);
            foreach (var week in state.Weeks)
                yield return Week(week, state.SelectedDay, style);
        }

        if (state.HasMore
            && (state.Phase is ActivityLogPhase.Ready or ActivityLogPhase.Empty
                || state.Phase == ActivityLogPhase.Loading && state.Weeks.Count > 0))
        {
            var loading = state.Phase == ActivityLogPhase.Loading;
            var row = new List<Element>();
            if (loading)
                row.Add(new Progress(Prefix + ".more.loading") { Title = string.Empty, AccessibilityText = Text("Common_Loading") });
            row.Add(style.Button(Prefix + ".load-more", Text(loading ? "Common_Loading" : "Common_LoadMore"),
                controller.LoadMoreActivityLog, NextButtonRole.Secondary, enabled: !loading));
            yield return new Surface(Prefix + ".load-more.row")
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap,
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [.. row],
            };
        }
    }

    private Surface Legend(NextStyle style) => new(Prefix + ".legend")
    {
        Axis = "horizontal",
        Spacing = SourceUiLayout.ItemGap,
        Alignment = "center",
        Children =
        [
            NextStyle.Dot(Prefix + ".legend.input.dot", style.Appearance.Accent, 12),
            style.Text(Prefix + ".legend.input", Text("ActivityLog_Input"), SourceTextRole.Caption1),
            NextStyle.Dot(Prefix + ".legend.output.dot", style.Appearance.Warning, 12),
            style.Text(Prefix + ".legend.output", Text("ActivityLog_Output"), SourceTextRole.Caption1),
        ],
    };

    private Surface Week(ActivityLogWeek week, DateTime? selectedDay, NextStyle style)
    {
        var culture = CultureInfo.CurrentUICulture;
        var id = $"{Prefix}.week.{week.WeekStart:yyyyMMdd}";
        var children = new List<Element>
        {
            new Surface(id + ".header")
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap,
                Alignment = "center",
                FlexibleWidth = true,
                Children =
                [
                    new Surface(id + ".range.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children = [style.Text(id + ".range", ActivityLogWeekHeader.Format(week, culture),
                            SourceTextRole.Body1Bold)],
                    },
                    style.Text(id + ".minutes", string.Format(culture, Text("ActivityLog_WeekMinutes"),
                        week.TotalMinutes), SourceTextRole.Caption1, NextTextTone.Secondary),
                ],
            },
            new Surface(id + ".days")
            {
                Axis = "horizontal",
                Spacing = 2,
                Alignment = "top",
                FlexibleWidth = true,
                Children = [.. week.Days.Select(day =>
                    Day(day, selectedDay?.Date == day.Date.Date, style))],
            },
        };
        if (selectedDay is { } selected
            && week.Days.FirstOrDefault(day => day.Date.Date == selected.Date) is { } detail)
            children.Add(Detail(detail, style));
        return style.Card(id, [.. children], spacing: SourceUiLayout.ItemGap, padding: SourceUiLayout.ItemGap);
    }

    private Surface Day(ActivityLogDay day, bool selected, NextStyle style)
    {
        var culture = CultureInfo.CurrentUICulture;
        var id = $"{Prefix}.day.{day.Date:yyyyMMdd}";
        var narrow = style.ViewportWidth < 768;
        var weekday = day.Date.ToString("ddd", culture);
        var name = style.Text(id + ".name", narrow ? weekday[..1] : weekday, SourceTextRole.Caption1,
            NextTextTone.Secondary);
        Element symbol;
        if (!day.Plans.Any(plan => plan.Items.Count > 0))
        {
            symbol = new Surface(id + ".rest.frame")
            {
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                Alignment = "center",
                Opacity = narrow ? 1 : 0.4,
                Children = [narrow
                    ? style.Text(id + ".rest", " ", SourceTextRole.Caption1)
                    : style.Text(id + ".rest", Text("ActivityLog_Rest"), SourceTextRole.Caption1,
                        NextTextTone.Secondary)],
            };
        }
        else
        {
            var count = day.Plans.Sum(plan => plan.CompletedCount);
            var total = day.Plans.Sum(plan => plan.TotalCount);
            var categories = day.HasInput && day.HasOutput
                ? $"{Text("ActivityLog_Input")}, {Text("ActivityLog_Output")}"
                : Text(day.HasInput ? "ActivityLog_Input" : "ActivityLog_Output");
            var accessible = $"{day.Date.ToString("ddd, MMM d", culture)}, "
                + $"{day.TotalMinutes} {Text("Common_MinutesShort")}, "
                + $"{categories}, {count}/{total} {Text("PlanSummary_Completed")}";
            symbol = new ActionButton(id)
            {
                Style = "plain",
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                FlexibleWidth = true,
                AccessibilityText = accessible,
                AccessibilitySelected = selected,
                Action = () => controller.SelectActivityLogDay(day.Date),
                // Source ActivityLogView.cs:299-306 frames the plain day button at 44 pt before its
                // identifier, so the identified element is 44 pt tall.
                // A frame on a plain button label adds no hit area; ContentShape makes the 44 pt frame tappable.
                Children = [DayMark(day, count, total, id, style)
                    .Frame(minHeight: SourceUiLayout.MinimumTouchHeight)
                    .ContentShape(Shape.Rectangle)],
            };
        }
        // Source ActivityLogView.cs:308: VStack(name, symbol) keeps the weekday at the leading edge.
        return new Surface(id + ".cell")
        {
            Spacing = 4,
            Alignment = "leading",
            FlexibleWidth = true,
            // The Next horizontal Surface centers its children vertically, so every day keeps the
            // same symbol height and the weekday letters stay on one line.
            Children = [name, new Surface(id + ".symbol")
            {
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                FlexibleWidth = true,
                Alignment = "center",
                Children = [symbol],
            }],
        };
    }

    private static Element DayMark(ActivityLogDay day, int count, int total, string id, NextStyle style)
    {
        if (day.TotalMinutes <= 0)
            return style.Text(id + ".count", $"{count}/{total}", SourceTextRole.Caption1,
                day.AllPlansCompleted ? NextTextTone.Success : NextTextTone.Secondary);
        var size = day.TotalMinutes < 10 ? 12 : day.TotalMinutes < 25 ? 20 : 28;
        var input = style.Appearance.Accent;
        var output = style.Appearance.Warning;
        var success = style.Appearance.Success;
        if (day.HasInput && day.HasOutput)
        {
            var marks = new List<Element>
            {
                new Surface(id + ".dots")
                {
                    Axis = "horizontal",
                    Spacing = 0,
                    Alignment = "center",
                    Children =
                    [
                        NextStyle.Dot(id + ".dot.input", input, size / 2.0),
                        NextStyle.Dot(id + ".dot.output", output, size / 2.0),
                    ],
                },
            };
            if (day.AllPlansCompleted)
                marks.Add(NextStyle.Glyph(id + ".done", "checkmark.circle.fill", AppColors.Success, 12));
            return new Surface(id + ".mark")
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                Children = [.. marks],
            };
        }
        var color = day.HasInput ? input : output;
        var diameter = size + (day.AllPlansCompleted ? 4 : 0);
        return new AppCircle(id + ".dot")
        {
            Diameter = diameter,
            FillLight = color.Light,
            FillDark = color.Dark,
            BorderLight = day.AllPlansCompleted ? success.Light : string.Empty,
            BorderDark = day.AllPlansCompleted ? success.Dark : string.Empty,
            BorderWidth = day.AllPlansCompleted ? 2 : 0,
        };
    }

    private Surface Detail(ActivityLogDay day, NextStyle style)
    {
        var culture = CultureInfo.CurrentUICulture;
        var id = $"{Prefix}.detail.{day.Date:yyyyMMdd}";
        var count = day.Plans.Sum(plan => plan.CompletedCount);
        var total = day.Plans.Sum(plan => plan.TotalCount);
        var rows = new List<Element>
        {
            new Divider(id + ".divider"),
            Row(id + ".header",
                style.Text(id + ".date", day.Date.ToString("ddd, MMM d", culture), SourceTextRole.Body1Bold),
                style.Text(id + ".completed", $"{count}/{total} {Text("PlanSummary_Completed")}",
                    SourceTextRole.Caption1, day.AllPlansCompleted ? NextTextTone.Success : NextTextTone.Secondary)),
        };
        var planNumber = 1;
        for (var planOrdinal = 0; planOrdinal < day.Plans.Count; planOrdinal++)
        {
            var plan = day.Plans[planOrdinal];
            var planId = $"{id}.plan.{planOrdinal}";
            var isAdHoc = plan.Items.Count > 0 && plan.Items.All(item =>
                item.PlanItemId.StartsWith("adhoc-", StringComparison.Ordinal));
            if (day.Plans.Count > 1 || isAdHoc)
            {
                var title = isAdHoc ? Text("PlanSummary_Freeform") : $"{Text("PlanSummary_Plan")} {planNumber}";
                rows.Add(style.Text(planId + ".title",
                    $"{title} ({plan.GeneratedAt.ToLocalTime().ToString("h:mm tt", culture)})",
                    SourceTextRole.Caption1, NextTextTone.Secondary));
            }
            for (var entryOrdinal = 0; entryOrdinal < plan.Items.Count; entryOrdinal++)
                rows.Add(Entry(plan.Items[entryOrdinal], isAdHoc,
                    $"{Prefix}.entry.{day.Date:yyyyMMdd}.{planOrdinal}.{entryOrdinal}", style));
            rows.Add(new Divider(planId + ".divider"));
            rows.Add(Row(planId + ".total",
                style.Text(planId + ".total.label", Text("PlanSummary_TotalTime"), SourceTextRole.Caption1,
                    NextTextTone.Secondary),
                style.Text(planId + ".total.value", $"{plan.TotalMinutesSpent} {Text("Common_MinutesShort")}",
                    SourceTextRole.Caption1)));
            if (!isAdHoc)
                planNumber++;
        }
        return new Surface(id)
        {
            Spacing = SourceUiLayout.ItemGap,
            Alignment = "leading",
            FlexibleWidth = true,
            Children = [.. rows],
        };
    }

    // A flexible leading label and a trailing value on one line.
    private static Surface Row(string id, Element label, Element value) => new(id)
    {
        Axis = "horizontal",
        Spacing = SourceUiLayout.ItemGap,
        Alignment = "center",
        FlexibleWidth = true,
        Children =
        [
            new Surface(id + ".label.frame") { FlexibleWidth = true, FrameAlignment = "leading", Children = [label] },
            value,
        ],
    };

    private static Surface Entry(ActivityLogEntry entry, bool isAdHoc, string id, NextStyle style)
    {
        var color = entry.Category == ActivityCategory.Input ? style.Appearance.Accent : style.Appearance.Warning;
        var caption = string.Join(" \u00b7 ", new[] { entry.ResourceTitle, entry.SkillName }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var labels = new List<Element>
        {
            style.Text(id + ".name", Text(ActivityNameKey(entry.ActivityType)), SourceTextRole.Body2,
                entry.IsCompleted ? NextTextTone.Body : NextTextTone.Secondary),
        };
        if (caption.Length > 0)
            labels.Add(style.Text(id + ".caption", caption, SourceTextRole.Caption1, NextTextTone.Secondary,
                lineLimit: 1));
        var duration = isAdHoc
            ? $"{entry.MinutesSpent} {Text("Common_MinutesShort")}"
            : $"{entry.MinutesSpent}/{entry.EstimatedMinutes} {Text("Common_MinutesShort")}";
        return new Surface(id)
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap,
            Alignment = "center",
            FlexibleWidth = true,
            Children =
            [
                NextStyle.Glyph(id + ".check", entry.IsCompleted ? "checkmark.circle.fill" : "circle",
                    entry.IsCompleted ? AppColors.Success : AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                NextStyle.Dot(id + ".category", color, 12),
                new Surface(id + ".labels")
                {
                    Spacing = 2,
                    Alignment = "leading",
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [.. labels],
                },
                style.Text(id + ".duration", duration, SourceTextRole.Caption1, NextTextTone.Secondary),
            ],
        };
    }

    /// <summary>Source ActivityLogView.ActivityNameKey.</summary>
    internal static string ActivityNameKey(PlanActivityType activity) => activity switch
    {
        PlanActivityType.VocabularyReview => "Activity_VocabularyReview",
        PlanActivityType.Reading => "Activity_Reading",
        PlanActivityType.Listening => "Activity_Listening",
        PlanActivityType.Shadowing => "Activity_Shadowing",
        PlanActivityType.Cloze => "Activity_ClozeExercise",
        PlanActivityType.Translation => "Activity_Translate",
        PlanActivityType.Writing => "Activity_Writing",
        PlanActivityType.SceneDescription => "Activity_DescribeScene",
        PlanActivityType.Conversation => "Activity_Conversation",
        PlanActivityType.VocabularyGame => "Activity_VocabMatching",
        PlanActivityType.VideoWatching => "Activity_VideoWatching",
        PlanActivityType.NumberDrill => "Activity_NumberDrill",
        _ => "Activity_Generic",
    };
}
