using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

// Source DashboardView (mode switch), ChooseOwnView, ChooseOwnSelectorView and PlanInsightView.
// Texts and IDs match the old head.
internal static class DashboardChooseOwn
{
    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>
    /// Source DashboardView.ModeButton: the selected mode is a primary button, the other an
    /// outline button, both filling the row.
    /// </summary>
    internal static Element ModeSwitch(AppController controller)
    {
        var style = controller.Style;
        var mode = controller.Dashboard.Mode;
        var radius = style.Appearance.BootstrapRadius;
        ActionButton Mode(string key, string title, NativeDashboardMode value, bool first)
        {
            var button = style.Button(key, title, () => controller.SelectDashboardMode(value),
                mode == value ? AppButtonRole.Primary : AppButtonRole.Outline, fullWidth: true,
                selected: mode == value);
            // Source button group: square inner corners, the outer corners keep the button radius.
            button.CornerRadii = first ? (radius, radius, 0, 0) : (0, 0, radius, radius);
            return button;
        }
        // Source Features/Dashboard/DashboardView.cs:43-57: a joined button group that fills the
        // row and overlaps the buttons by the border width.
        return new CustomLayout("native.dashboard.mode")
        {
            Layout = new AppButtonGroupLayout(style.Appearance.BootstrapBaseButtonBorderWidth),
            Children =
            [
                Mode("native.dashboard.mode.today", Text(NativeText.Today), NativeDashboardMode.TodaysPlan, true),
                Mode("native.dashboard.mode.chooseown", Text("Dashboard_ChooseMyOwn"), NativeDashboardMode.ChooseOwn, false),
            ],
        }.AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier("native.dashboard.mode");
    }

    internal static string ChooseOwnSymbol(string route) => route switch
    {
        "conversation" => "bubble.left.and.bubble.right",
        "scene" => "photo",
        "translation" => "character.book.closed",
        "cloze" => "puzzlepiece",
        "writing" => "square.and.pencil",
        "diary" => "book.pages",
        "reading" => "book",
        "vocab-quiz" => "checklist",
        "vocab-matching" => "square.grid.3x3",
        "shadowing" => "waveform",
        "how-do-you-say" => "bubble.left",
        "minimal-pairs" => "ear",
        "word-association" => "lightbulb",
        "numberdrill" => "number",
        _ => "questionmark",
    };

    /// <summary>
    /// A tile opens when the source can open it and Next draws its page; the source enables
    /// every implemented route.
    /// </summary>
    internal static bool CanLaunch(string route) =>
        route == "vocab-quiz"
        || NativeActivityCatalog.IsImplemented(route) && ActivityPages.SupportsRoute(route);

    internal static IEnumerable<Element> ChooseOwn(AppController controller)
    {
        var style = controller.Style;
        var state = controller.Dashboard;
        if (state.ChooseOwn is not { } choice)
        {
            yield return style.Text("native.dashboard.chooseown.status", Text("Common_Loading"), TextRole.Body1,
                AppTextTone.Secondary);
            yield break;
        }
        if (choice.ErrorKey is { } error)
        {
            yield return style.InlineMessage("native.dashboard.chooseown.error", Text(error),
                NativeMessageKind.Error, Text, compact: true);
            yield return style.Button("native.dashboard.chooseown.retry", Text(NativeText.Retry),
                controller.RetryChooseOwn, AppButtonRole.Secondary, !controller.IsBusy);
            yield break;
        }
        var resources = choice.Resources.IsDefault ? [] : choice.Resources;
        var skills = choice.Skills.IsDefault ? [] : choice.Skills;
        var selected = choice.SelectedResourceIds.IsDefault ? [] : choice.SelectedResourceIds;
        var selectedTitles = resources.Where(option => selected.Contains(option.Id, StringComparer.Ordinal))
            .Select(option => option.Title);
        var skillTitle = skills.FirstOrDefault(option => option.Id == choice.SelectedSkillId)?.Title;
        yield return style.Card("native.dashboard.chooseown.selectors",
        [
            style.Button("native.dashboard.chooseown.resources",
                $"{Text("Dashboard_LearningResourcesLabel")} ({selected.Length})",
                () => controller.OpenChooseOwnSelector("resources"), AppButtonRole.Secondary, fullWidth: true),
            style.Text("native.dashboard.chooseown.resources.selected", string.Join(", ", selectedTitles),
                TextRole.Small, AppTextTone.Secondary),
            style.Button("native.dashboard.chooseown.skill", Text("Dashboard_SkillProfileLabel"),
                () => controller.OpenChooseOwnSelector("skill"), AppButtonRole.Secondary, fullWidth: true),
            style.Text("native.dashboard.chooseown.skill.selected", skillTitle ?? string.Empty,
                TextRole.Small, AppTextTone.Secondary),
        ], spacing: LayoutMetrics.ItemGap);

        yield return style.Text("native.dashboard.chooseown.activities.title", Text("Dashboard_Activities"),
            TextRole.Title2, heading: true);
        var isTablet = style.ViewportWidth >= 768;
        var all = NativeDashboardPresenter.ChooseOwnActivities;
        if (!isTablet && all.Length > 6)
            yield return style.Button("native.dashboard.chooseown.activities.toggle",
                Text(choice.ShowAllActivities ? "Dashboard_ShowLess" : "Dashboard_SeeAll"),
                () => controller.ExpandChooseOwnActivities(!choice.ShowAllActivities), AppButtonRole.Secondary);
        var visible = isTablet || choice.ShowAllActivities ? all : all.Take(6);
        yield return new VGrid("native.dashboard.chooseown.grid")
        {
            Columns = LayoutMetrics.ActivityColumns(style.ViewportWidth, style.TextScale),
            Spacing = LayoutMetrics.ItemGap,
            RowSpacing = LayoutMetrics.ItemGap,
            Children = [.. visible.Select(activity => Tile(controller, style, activity))],
        };
    }

    private static ActionButton Tile(AppController controller, AppStyle style, NativeChooseOwnActivity activity)
    {
        var id = $"native.dashboard.chooseown.activity.{activity.Route}";
        var label = Text(activity.LabelKey);
        var route = activity.Route;
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = CanLaunch(route) && !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            FlexibleWidth = true,
            AccessibilityText = label,
            Action = () => controller.LaunchChooseOwnActivity(route),
            Children =
            [
                style.Card(id + ".card",
                [
                    AppStyle.Glyph(id + ".symbol", ChooseOwnSymbol(route), imageScale: AppStyle.SourceImageScale),
                    style.Text(id + ".title", label, TextRole.Body1Strong),
                ]),
            ],
        };
    }

    /// <summary>
    /// Source ChooseOwnSelectorView: the resource switches or the skill choices, searchable.
    /// <paramref name="donePlacement"/> is the toolbar placement of Done; the default is the iOS
    /// placement, and the macOS sheet passes its own.
    /// </summary>
    internal static Element SelectorPage(AppController controller, string donePlacement = "primaryAction")
    {
        var style = controller.Style;
        if (controller.ChooseOwnSelector is not { } kind || controller.Dashboard.ChooseOwn is not { } selection)
            return style.Text("native.dashboard.chooseown.selector.loading", Text("Common_Loading"),
                TextRole.Body1);
        var isResource = kind == "resources";
        var prefix = isResource ? "native.dashboard.chooseown.resource" : "native.dashboard.chooseown.skill";
        var options = isResource ? controller.ChooseOwnResourceOrder() : selection.Skills;
        var search = controller.ChooseOwnSearch;
        var visible = (options.IsDefault ? [] : options)
            .Where(option => option.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        var rows = new List<Element>();
        if (!isResource)
            rows.Add(new ActionButton($"{prefix}.clear")
            {
                Title = Text("Common_Clear"),
                Action = () => controller.SelectChooseOwn(null),
            });
        foreach (var option in visible)
        {
            var id = option.Id;
            var key = $"{prefix}.{Uri.EscapeDataString(id)}";
            if (isResource)
            {
                // Issue 244: several can be chosen, so each row is a system switch.
                var chosen = !selection.SelectedResourceIds.IsDefault && selection.SelectedResourceIds.Contains(id);
                rows.Add(new Toggle(key)
                {
                    Title = option.Title,
                    TintLight = AppColors.SwitchTrack.Light,
                    TintDark = AppColors.SwitchTrack.Dark,
                    IsOn = chosen,
                    AccessibilityText = option.Title,
                    Changed = isOn =>
                    {
                        if (isOn != chosen)
                            controller.SelectChooseOwn(id);
                    },
                });
                continue;
            }
            rows.Add(new Surface(key + ".row")
            {
                Axis = "horizontal",
                FlexibleWidth = true,
                Children =
                [
                    new ActionButton(key) { Title = option.Title, Action = () => controller.SelectChooseOwn(id) },
                    new Spacer(key + ".spacer"),
                    AppStyle.Glyph(key + ".mark", selection.SelectedSkillId == id ? "checkmark" : "circle", imageScale: AppStyle.SourceImageScale),
                ],
            });
        }
        var list = new Form(prefix + ".screen")
        {
            Title = Text(isResource ? "Dashboard_LearningResourcesLabel" : "Dashboard_SkillProfileLabel"),
            TitleDisplayMode = "inline",
            SearchEnabled = true,
            SearchText = search,
            SearchPrompt = Text("Resources_SearchPlaceholder"),
            SearchChanged = controller.FilterChooseOwn,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            Children = [new Section(prefix + ".rows") { Children = [.. rows] }],
        };
        return new Toolbar(prefix + ".toolbar")
        {
            Children =
            [
                list,
                new ToolbarItem(prefix + ".done.item")
                {
                    Placement = donePlacement,
                    Children =
                    [
                        new ActionButton(prefix + ".done")
                        {
                            Title = Text("Common_Done"),
                            Action = controller.DismissChooseOwnSelector,
                        },
                    ],
                },
            ],
        };
    }

    /// <summary>Source PlanInsightView: the narrative card, or the rationale when there is none.</summary>
    internal static Element? Insight(AppController controller)
    {
        var style = controller.Style;
        var state = controller.Dashboard;
        if (state.Narrative is { } narrative)
        {
            var expanded = controller.InsightExpanded;
            var rows = new List<Element>
            {
                new ActionButton("native.plan.insight.toggle")
                {
                    Style = "plain",
                    FlexibleWidth = true,
                    MinHeight = LayoutMetrics.MinimumTouchHeight,
                    // Source PlanInsightView: the button reads its title, then the chevron's state.
                    AccessibilityText = Text("Dashboard_TodaysInsight") + ", "
                        + Text(expanded ? "Dashboard_InsightExpanded" : "Dashboard_InsightCollapsed"),
                    Action = controller.ToggleInsight,
                    Children =
                    [
                        new Surface("native.plan.insight.header")
                        {
                            Axis = "horizontal",
                            Spacing = LayoutMetrics.ItemGap,
                            FlexibleWidth = true,
                            MinHeight = LayoutMetrics.MinimumTouchHeight,
                            Children =
                            [
                                AppStyle.Glyph("native.plan.insight.symbol", "lightbulb", imageScale: AppStyle.SourceImageScale),
                                // Source: the title is flexible width (no spacer), so it takes the
                                // free width before the symbols and stays on one line.
                                new Surface("native.plan.insight.titlebox")
                                {
                                    FlexibleWidth = true,
                                    FrameAlignment = "leading",
                                    LayoutPriority = 1,
                                    Children = [style.Text("native.plan.insight.title",
                                        Text("Dashboard_TodaysInsight"), TextRole.Body2)],
                                },
                                AppStyle.Glyph("native.plan.insight.chevron",
                                    expanded ? "chevron.up" : "chevron.down", AppColors.Text, imageScale: AppStyle.SourceImageScale),
                            ],
                        },
                    ],
                },
            };
            if (expanded)
                rows.AddRange(InsightDetails(controller, style, state, narrative));
            return style.Card("native.plan.insight", [.. rows], spacing: LayoutMetrics.PageGap);
        }
        if (string.IsNullOrWhiteSpace(state.Rationale))
            return null;
        var rationale = new List<Element>();
        var names = (state.Cards.IsDefault ? [] : state.Cards).Select(card => card.ResourceTitle)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length > 0)
            rationale.Add(style.Text("native.plan.rationale.resources", string.Join(", ", names),
                TextRole.Small, AppTextTone.Secondary));
        rationale.Add(style.Text("native.plan.rationale.text", state.Rationale, TextRole.Small,
            AppTextTone.Secondary));
        return style.Card("native.plan.rationale", [.. rationale], spacing: LayoutMetrics.ItemGap);
    }

    private static IEnumerable<Element> InsightDetails(AppController controller, AppStyle style,
        NativeDashboardState state, PlanNarrativeDto narrative)
    {
        if (!string.IsNullOrWhiteSpace(narrative.Story))
            yield return style.Text("native.plan.insight.story", narrative.Story, TextRole.Body2);
        var index = 0;
        foreach (var resource in narrative.Resources)
        {
            if (string.IsNullOrWhiteSpace(resource.Title))
                continue;
            var key = $"native.plan.insight.resource.{Uri.EscapeDataString(resource.Id ?? index.ToString(CultureInfo.InvariantCulture))}";
            index++;
            // Source PlanInsightView.cs:52-84: the title opens the resource in the Library
            // (ApplicationController.OpenResourceFromDashboard, App/ApplicationController.cs:1044).
            var resourceId = resource.Id;
            yield return new ActionButton(key)
            {
                Style = "plain",
                IsEnabled = !string.IsNullOrWhiteSpace(resourceId),
                Action = () => controller.OpenResourceFromStudy(resourceId),
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                AccessibilityText = resource.Title,
                Children =
                [
                    new Surface(key + ".label")
                    {
                        Axis = "horizontal",
                        Spacing = LayoutMetrics.ItemGap,
                        Children =
                        [
                            AppStyle.Glyph(key + ".symbol", ResourceSymbol(resource.MediaType), imageScale: AppStyle.SourceImageScale),
                            style.Text(key + ".title", resource.Title, TextRole.Body2Strong,
                                AppTextTone.Primary),
                        ],
                    },
                ],
            };
            if (!string.IsNullOrWhiteSpace(resource.SelectionReason))
                yield return style.Text(key + ".reason", resource.SelectionReason, TextRole.Small,
                    AppTextTone.Secondary);
        }
        if (narrative.VocabInsight is { } vocab)
        {
            yield return style.Text("native.plan.insight.vocab", string.Join(" · ",
            [
                $"{vocab.NewCount} {Text("Dashboard_InsightNew")}",
                $"{vocab.ReviewCount} {Text("Dashboard_InsightReview")}",
                $"{vocab.TotalDue} {Text("Dashboard_InsightTotalDue")}",
            ]), TextRole.SmallStrong);
            if (vocab.AverageMastery > 0)
                yield return style.Text("native.plan.insight.mastery", Format("Dashboard_InsightMastery",
                        (vocab.AverageMastery * 100).ToString("F0", CultureInfo.CurrentCulture)),
                    TextRole.Small, AppTextTone.Secondary);
            if (vocab.PreviewWords.Count > 0)
                yield return style.Button("native.plan.insight.preview", Text("Dashboard_PreviewPlanVocabulary"),
                    controller.OpenFlashcardPreview, AppButtonRole.Outline, enabled: !controller.IsBusy,
                    symbol: "square.stack");
            if (!state.StrugglingCategories.IsDefaultOrEmpty)
                yield return CategoryRow(style, state.StrugglingCategories, Text("Dashboard_StrugglingWith"),
                    "native.plan.insight.struggling", CategoryKind.Struggling);
            if (!state.NewCategories.IsDefaultOrEmpty)
                yield return CategoryRow(style, state.NewCategories, Text("Dashboard_NewToYou"),
                    "native.plan.insight.new", CategoryKind.New);
            // The source tier is green badges only; the heading keeps the tier from being
            // conveyed by color alone.
            if (!state.DoingWellCategories.IsDefaultOrEmpty)
                yield return CategoryRow(style, state.DoingWellCategories, Text("Dashboard_DoingWellWith"),
                    "native.plan.insight.doingwell", CategoryKind.DoingWell);
            if (!string.IsNullOrWhiteSpace(vocab.PatternInsight))
                yield return style.Alert("native.plan.insight.pattern", vocab.PatternInsight, NativeMessageKind.Info,
                    compact: true);
            // Each is a stored term, shown without the white space it was stored with (issue 481).
            var sampleTerms = NativeShownTerm.Listed(vocab.SampleStrugglingWords);
            if (sampleTerms.Count > 0)
            {
                var hasStruggling = !state.StrugglingCategories.IsDefaultOrEmpty;
                yield return new Surface("native.plan.insight.sample-words")
                {
                    Axis = "horizontal",
                    Spacing = LayoutMetrics.ItemGap,
                    Children =
                    [
                        AppStyle.Glyph("native.plan.insight.sample-words.symbol",
                            hasStruggling ? "arrow.turn.down.right" : "sparkles", AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                        style.Text("native.plan.insight.sample-words.text", Format(hasStruggling
                                ? "Dashboard_WordsToReview" : "Dashboard_WordsToDiscover",
                            string.Join(", ", sampleTerms)), TextRole.Small, AppTextTone.Secondary),
                    ],
                };
            }
        }
        if (narrative.FocusAreas.Count > 0)
        {
            yield return style.Text("native.plan.insight.focus.title", Text("Dashboard_FocusAreas"),
                TextRole.Body2Strong);
            var area = 0;
            foreach (var focus in narrative.FocusAreas)
                yield return style.Text($"native.plan.insight.focus.{area++}", $"\u2022 {focus}",
                    TextRole.Small);
        }
    }

    private enum CategoryKind { Struggling, New, DoingWell }

    private static Surface CategoryRow(AppStyle style, ImmutableArray<TagInsightDto> categories, string heading,
        string id, CategoryKind kind)
    {
        var appearance = style.Appearance;
        var fill = kind switch
        {
            CategoryKind.Struggling => appearance.Warning,
            CategoryKind.New => appearance.BootstrapSecondary,
            _ => appearance.Success,
        };
        var foreground = kind switch
        {
            CategoryKind.Struggling => new ColorPair("#212529", "#212529"),
            CategoryKind.New => appearance.OnBootstrapSecondary,
            _ => new ColorPair("#FFFFFF", "#FFFFFF"),
        };
        var pills = categories.Select((category, index) => new Surface($"{id}.pill.{index}")
        {
            PaddingTop = 5,
            PaddingBottom = 5,
            PaddingLeading = 9,
            PaddingTrailing = 9,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            Children =
            [
                style.Text($"{id}.pill.{index}.text", kind == CategoryKind.New
                        ? category.Tag
                        : $"{category.Tag} ({category.AverageAccuracy:P0})",
                    TextRole.BadgeSmall, color: foreground),
            ],
        });
        return new Surface(id)
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = "leading",
            Children =
            [
                new Surface(id + ".heading")
                {
                    Axis = "horizontal",
                    Spacing = LayoutMetrics.ItemGap,
                    Children =
                    [
                        AppStyle.Glyph(id + ".symbol", kind switch
                        {
                            CategoryKind.Struggling => "exclamationmark.triangle",
                            CategoryKind.New => "sparkles",
                            _ => "checkmark.circle",
                        }, AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                        style.Text(id + ".title", heading, TextRole.Small, AppTextTone.Secondary),
                    ],
                },
                new VGrid(id + ".grid")
                {
                    Columns = style.ViewportWidth < 768 ? 2 : 3,
                    Spacing = LayoutMetrics.ItemGap,
                    RowSpacing = LayoutMetrics.ItemGap,
                    Children = [.. pills],
                },
            ],
        };
    }

    private static string ResourceSymbol(string? mediaType) => mediaType switch
    {
        "Video" => "video",
        "Podcast" => "mic",
        "Text" => "text.book.closed",
        "Vocabulary List" => "list.bullet",
        _ => "book",
    };
}
