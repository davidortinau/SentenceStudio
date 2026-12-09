using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Next;

// Source DashboardView (mode switch), ChooseOwnView, ChooseOwnSelectorView and PlanInsightView.
// Texts and IDs match the old head.
internal static class DashboardChooseOwn
{
    private static string Text(string key) => NextApplicationController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    /// <summary>
    /// Source DashboardView.ModeButton: the selected mode is a primary button, the other an
    /// outline button, both filling the row.
    /// </summary>
    internal static Element ModeSwitch(NextApplicationController controller)
    {
        var style = controller.Style;
        var mode = controller.Dashboard.Mode;
        var radius = style.Appearance.BootstrapRadius;
        ActionButton Mode(string key, string title, NativeDashboardMode value, bool first)
        {
            var button = style.Button(key, title, () => controller.SelectDashboardMode(value),
                mode == value ? NextButtonRole.Primary : NextButtonRole.Outline, fullWidth: true,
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
        || NativeActivityCatalog.IsImplemented(route) && NextActivities.SupportsRoute(route);

    internal static IEnumerable<Element> ChooseOwn(NextApplicationController controller)
    {
        var style = controller.Style;
        var state = controller.Dashboard;
        if (state.ChooseOwn is not { } choice)
        {
            yield return style.Text("native.dashboard.chooseown.status", Text("Common_Loading"), SourceTextRole.Body1,
                NextTextTone.Secondary);
            yield break;
        }
        if (choice.ErrorKey is { } error)
        {
            yield return style.InlineMessage("native.dashboard.chooseown.error", Text(error),
                NativeMessageKind.Error, Text, compact: true);
            yield return style.Button("native.dashboard.chooseown.retry", Text(NativeText.Retry),
                controller.RetryChooseOwn, NextButtonRole.Secondary, !controller.IsBusy);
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
                () => controller.OpenChooseOwnSelector("resources"), NextButtonRole.Secondary, fullWidth: true),
            style.Text("native.dashboard.chooseown.resources.selected", string.Join(", ", selectedTitles),
                SourceTextRole.Small, NextTextTone.Secondary),
            style.Button("native.dashboard.chooseown.skill", Text("Dashboard_SkillProfileLabel"),
                () => controller.OpenChooseOwnSelector("skill"), NextButtonRole.Secondary, fullWidth: true),
            style.Text("native.dashboard.chooseown.skill.selected", skillTitle ?? string.Empty,
                SourceTextRole.Small, NextTextTone.Secondary),
        ], spacing: SourceUiLayout.ItemGap);

        yield return style.Text("native.dashboard.chooseown.activities.title", Text("Dashboard_Activities"),
            SourceTextRole.Title2, heading: true);
        var isTablet = style.ViewportWidth >= 768;
        var all = NativeDashboardPresenter.ChooseOwnActivities;
        if (!isTablet && all.Length > 6)
            yield return style.Button("native.dashboard.chooseown.activities.toggle",
                Text(choice.ShowAllActivities ? "Dashboard_ShowLess" : "Dashboard_SeeAll"),
                () => controller.ExpandChooseOwnActivities(!choice.ShowAllActivities), NextButtonRole.Secondary);
        var visible = isTablet || choice.ShowAllActivities ? all : all.Take(6);
        yield return new VGrid("native.dashboard.chooseown.grid")
        {
            Columns = SourceUiLayout.ActivityColumns(style.ViewportWidth, style.TextScale),
            Spacing = SourceUiLayout.ItemGap,
            RowSpacing = SourceUiLayout.ItemGap,
            Children = [.. visible.Select(activity => Tile(controller, style, activity))],
        };
    }

    private static ActionButton Tile(NextApplicationController controller, NextStyle style, NativeChooseOwnActivity activity)
    {
        var id = $"native.dashboard.chooseown.activity.{activity.Route}";
        var label = Text(activity.LabelKey);
        var route = activity.Route;
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = CanLaunch(route) && !controller.IsBusy,
            MinHeight = SourceUiLayout.MinimumTouchHeight,
            FlexibleWidth = true,
            AccessibilityText = label,
            Action = () => controller.LaunchChooseOwnActivity(route),
            Children =
            [
                style.Card(id + ".card",
                [
                    NextStyle.Glyph(id + ".symbol", ChooseOwnSymbol(route), imageScale: NextStyle.SourceImageScale),
                    style.Text(id + ".title", label, SourceTextRole.Body1Strong),
                ]),
            ],
        };
    }

    /// <summary>
    /// Source ChooseOwnSelectorView: the resource switches or the skill choices, searchable.
    /// <paramref name="donePlacement"/> is the toolbar placement of Done; the default is the iOS
    /// placement, and the macOS sheet passes its own.
    /// </summary>
    internal static Element SelectorPage(NextApplicationController controller, string donePlacement = "primaryAction")
    {
        var style = controller.Style;
        if (controller.ChooseOwnSelector is not { } kind || controller.Dashboard.ChooseOwn is not { } selection)
            return style.Text("native.dashboard.chooseown.selector.loading", Text("Common_Loading"),
                SourceTextRole.Body1);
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
                    TintLight = AppColors.Primary.Light,
                    TintDark = AppColors.Primary.Dark,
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
                    NextStyle.Glyph(key + ".mark", selection.SelectedSkillId == id ? "checkmark" : "circle", imageScale: NextStyle.SourceImageScale),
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
    internal static Element? Insight(NextApplicationController controller)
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
                    MinHeight = SourceUiLayout.MinimumTouchHeight,
                    // Source PlanInsightView: the button reads its title, then the chevron's state.
                    AccessibilityText = Text("Dashboard_TodaysInsight") + ", "
                        + Text(expanded ? "Dashboard_InsightExpanded" : "Dashboard_InsightCollapsed"),
                    Action = controller.ToggleInsight,
                    Children =
                    [
                        new Surface("native.plan.insight.header")
                        {
                            Axis = "horizontal",
                            Spacing = SourceUiLayout.ItemGap,
                            FlexibleWidth = true,
                            MinHeight = SourceUiLayout.MinimumTouchHeight,
                            Children =
                            [
                                NextStyle.Glyph("native.plan.insight.symbol", "lightbulb", imageScale: NextStyle.SourceImageScale),
                                // Source: the title is flexible width (no spacer), so it takes the
                                // free width before the symbols and stays on one line.
                                new Surface("native.plan.insight.titlebox")
                                {
                                    FlexibleWidth = true,
                                    FrameAlignment = "leading",
                                    LayoutPriority = 1,
                                    Children = [style.Text("native.plan.insight.title",
                                        Text("Dashboard_TodaysInsight"), SourceTextRole.Body2)],
                                },
                                NextStyle.Glyph("native.plan.insight.chevron",
                                    expanded ? "chevron.up" : "chevron.down", AppColors.Text, imageScale: NextStyle.SourceImageScale),
                            ],
                        },
                    ],
                },
            };
            if (expanded)
                rows.AddRange(InsightDetails(controller, style, state, narrative));
            return style.Card("native.plan.insight", [.. rows], spacing: SourceUiLayout.PageGap);
        }
        if (string.IsNullOrWhiteSpace(state.Rationale))
            return null;
        var rationale = new List<Element>();
        var names = (state.Cards.IsDefault ? [] : state.Cards).Select(card => card.ResourceTitle)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length > 0)
            rationale.Add(style.Text("native.plan.rationale.resources", string.Join(", ", names),
                SourceTextRole.Small, NextTextTone.Secondary));
        rationale.Add(style.Text("native.plan.rationale.text", state.Rationale, SourceTextRole.Small,
            NextTextTone.Secondary));
        return style.Card("native.plan.rationale", [.. rationale], spacing: SourceUiLayout.ItemGap);
    }

    private static IEnumerable<Element> InsightDetails(NextApplicationController controller, NextStyle style,
        NativeDashboardState state, PlanNarrativeDto narrative)
    {
        if (!string.IsNullOrWhiteSpace(narrative.Story))
            yield return style.Text("native.plan.insight.story", narrative.Story, SourceTextRole.Body2);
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
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                AccessibilityText = resource.Title,
                Children =
                [
                    new Surface(key + ".label")
                    {
                        Axis = "horizontal",
                        Spacing = SourceUiLayout.ItemGap,
                        Children =
                        [
                            NextStyle.Glyph(key + ".symbol", ResourceSymbol(resource.MediaType), imageScale: NextStyle.SourceImageScale),
                            style.Text(key + ".title", resource.Title, SourceTextRole.Body2Strong,
                                NextTextTone.Primary),
                        ],
                    },
                ],
            };
            if (!string.IsNullOrWhiteSpace(resource.SelectionReason))
                yield return style.Text(key + ".reason", resource.SelectionReason, SourceTextRole.Small,
                    NextTextTone.Secondary);
        }
        if (narrative.VocabInsight is { } vocab)
        {
            yield return style.Text("native.plan.insight.vocab", string.Join(" · ",
            [
                $"{vocab.NewCount} {Text("Dashboard_InsightNew")}",
                $"{vocab.ReviewCount} {Text("Dashboard_InsightReview")}",
                $"{vocab.TotalDue} {Text("Dashboard_InsightTotalDue")}",
            ]), SourceTextRole.SmallStrong);
            if (vocab.AverageMastery > 0)
                yield return style.Text("native.plan.insight.mastery", Format("Dashboard_InsightMastery",
                        (vocab.AverageMastery * 100).ToString("F0", CultureInfo.CurrentCulture)),
                    SourceTextRole.Small, NextTextTone.Secondary);
            if (vocab.PreviewWords.Count > 0)
                yield return style.Button("native.plan.insight.preview", Text("Dashboard_PreviewPlanVocabulary"),
                    controller.OpenFlashcardPreview, NextButtonRole.Outline, enabled: !controller.IsBusy,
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
                    Spacing = SourceUiLayout.ItemGap,
                    Children =
                    [
                        NextStyle.Glyph("native.plan.insight.sample-words.symbol",
                            hasStruggling ? "arrow.turn.down.right" : "sparkles", AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                        style.Text("native.plan.insight.sample-words.text", Format(hasStruggling
                                ? "Dashboard_WordsToReview" : "Dashboard_WordsToDiscover",
                            string.Join(", ", sampleTerms)), SourceTextRole.Small, NextTextTone.Secondary),
                    ],
                };
            }
        }
        if (narrative.FocusAreas.Count > 0)
        {
            yield return style.Text("native.plan.insight.focus.title", Text("Dashboard_FocusAreas"),
                SourceTextRole.Body2Strong);
            var area = 0;
            foreach (var focus in narrative.FocusAreas)
                yield return style.Text($"native.plan.insight.focus.{area++}", $"\u2022 {focus}",
                    SourceTextRole.Small);
        }
    }

    private enum CategoryKind { Struggling, New, DoingWell }

    private static Surface CategoryRow(NextStyle style, ImmutableArray<TagInsightDto> categories, string heading,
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
            CategoryKind.Struggling => new SourceColorPair("#212529", "#212529"),
            CategoryKind.New => appearance.OnBootstrapSecondary,
            _ => new SourceColorPair("#FFFFFF", "#FFFFFF"),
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
                    SourceTextRole.BadgeSmall, color: foreground),
            ],
        });
        return new Surface(id)
        {
            Spacing = SourceUiLayout.ItemGap,
            Alignment = "leading",
            Children =
            [
                new Surface(id + ".heading")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.ItemGap,
                    Children =
                    [
                        NextStyle.Glyph(id + ".symbol", kind switch
                        {
                            CategoryKind.Struggling => "exclamationmark.triangle",
                            CategoryKind.New => "sparkles",
                            _ => "checkmark.circle",
                        }, AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                        style.Text(id + ".title", heading, SourceTextRole.Small, NextTextTone.Secondary),
                    ],
                },
                new VGrid(id + ".grid")
                {
                    Columns = style.ViewportWidth < 768 ? 2 : 3,
                    Spacing = SourceUiLayout.ItemGap,
                    RowSpacing = SourceUiLayout.ItemGap,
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
