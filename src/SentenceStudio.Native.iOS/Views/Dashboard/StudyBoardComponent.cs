using SentenceStudio.Services;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Views.Activities;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

/// <summary>
/// The Study screen for a returning learner (Study dashboard redesign): a header, a
/// focus column with the Guided and Self study cards, and one Activities card whose tiles keep a
/// fixed order. Exactly one focus is in use; today's plan is marked on its tiles. Every colour is
/// a theme role.
/// </summary>
internal static class StudyBoardComponent
{
    private const string Prefix = "native.study";
    private const double CardRadius = 16;

    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    internal static IEnumerable<Element> Sections(AppController controller, StudyMountainComponent mountain)
    {
        var style = controller.PageStyle;
        var state = controller.Dashboard;
        var column = NativeAdaptiveLayout.StudyBoardSideBySide(style.ViewportWidth, style.TextScale);
        mountain.Arrange(column, hasActivities: true, LayoutMetrics.PageGutter(style.ViewportWidth));
        yield return mountain.Measured(Header(controller, style, state, column ? null : mountain), "header");
        var focus = FocusColumn(controller, style, state);
        var activities = mountain.Measured(ActivitiesCard(controller, style, state), "activities");
        if (column)
        {
            // The focus column and the Activities card start at the same top edge.
            yield return new HStack(Prefix + ".columns")
            {
                Alignment = VerticalAlignment.Top,
                Spacing = LayoutMetrics.SectionGap,
                Children =
                [
                    new Surface(Prefix + ".focus")
                    {
                        Spacing = 0,
                        MinWidth = NativeAdaptiveLayout.StudyFocusColumnWidth,
                        MaxWidth = NativeAdaptiveLayout.StudyFocusColumnWidth,
                        // What the column is higher than its cards and the mountain goes under them, not half of it over them.
                        FrameAlignment = "topLeading",
                        Children = [Cards(focus, mountain), mountain.UnderCards],
                    },
                    activities,
                ],
            };
            yield break;
        }
        yield return new Surface(Prefix + ".focus")
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Children = [.. focus],
        };
        yield return activities;
    }

    /// <summary>
    /// The page in two halves for a partly folded foldable iPhone: the header and the focus
    /// column, and the Activities card.
    /// </summary>
    internal static (IEnumerable<Element> Focus, Element Activities) Halves(AppController controller, StudyMountainComponent mountain)
    {
        // On its side each half has half the window's width, and the tile grid takes its columns
        // from the width; upright the halves are one above the other, each as wide as the window.
        var whole = controller.PageStyle;
        var style = whole.ViewportWidth > whole.ViewportHeight
            ? whole.AtWidth(whole.ViewportWidth / 2)
            : whole;
        var state = controller.Dashboard;
        var column = !ReferenceEquals(style, whole);
        mountain.Arrange(column, hasActivities: false, LayoutMetrics.PhoneGutter);
        Element[] focus =
        [
            mountain.Measured(Header(controller, style, state, column ? null : mountain), "header"),
            new Surface(Prefix + ".focus")
            {
                Spacing = 0,
                FlexibleWidth = true,
                Children = column ? [Cards(FocusColumn(controller, style, state), mountain), mountain.UnderCards]
                    : [Cards(FocusColumn(controller, style, state), mountain)],
            },
        ];
        return (focus, ActivitiesCard(controller, style, state));
    }

    private static Element Cards(IEnumerable<Element> cards, StudyMountainComponent mountain) => mountain.Measured(new Surface(Prefix + ".focus.cards")
    {
        Spacing = LayoutMetrics.PageGap,
        FlexibleWidth = true,
        Children = [.. cards],
    }, "cards");

    // Header: the language, a one-line progress summary, and today's summary on the right.
    /// <param name="mountain">Today's mountain, where it stands beside the text; null where it is under the cards.</param>
    private static Surface Header(AppController controller, AppStyle style, NativeDashboardState state, StudyMountainComponent? mountain)
    {
        var language = Language(controller, style, state);
        var left = new List<Element> { mountain?.Measured(language, "language") ?? language };
        if (state.VocabSummary is { } vocab)
            left.Add(WordCounts(style, StudySummaryText.From(vocab, Text), mountain));
        // After any study today: what it changed. Before: what the plan holds.
        var right = new List<Element>();
        if (state.StudyToday is { HasStudied: true } today)
        {
            right.Add(style.Text(Prefix + ".today", Text("Study_Today"), TextRole.Small, AppTextTone.Secondary));
            if (today.Known > 0)
                right.Add(style.Text(Prefix + ".today.known", Format("Study_KnownToday", today.Known),
                    TextRole.SmallStrong, AppTextTone.Success));
            right.Add(style.Text(Prefix + ".today.moved", Format("Study_MovedUp", today.MovedUp), TextRole.SmallStrong));
        }
        else if (state.Narrative?.VocabInsight is { } insight && (insight.NewCount > 0 || insight.ReviewCount > 0))
            right.Add(style.Text(Prefix + ".today", Format("Study_PreviewCounts", insight.NewCount, insight.ReviewCount),
                TextRole.Small, AppTextTone.Secondary));
        if (state.CurrentStreak > 0)
            right.Add(new Surface(Prefix + ".streak")
            {
                PaddingTop = 4,
                PaddingBottom = 4,
                PaddingLeading = 8,
                PaddingTrailing = 8,
                CornerRadius = style.Appearance.BootstrapRadius,
                FillLight = AppColors.Warning.Light,
                FillDark = AppColors.Warning.Dark,
                Children = [style.Text(Prefix + ".streak.text", Format("Dashboard_DayStreak", state.CurrentStreak),
                    TextRole.Badge, color: AppColors.OnWarning)],
            });
        // Today's pill beside the language needs the width of the side-by-side board at the
        // current text size; narrower, it goes under the language, where its words keep a line.
        var stacked = NativeAdaptiveLayout.StudyHeaderStacked(style.ViewportWidth, style.TextScale);
        Element text = new Surface(Prefix + ".header.left")
        {
            Spacing = 2,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children = [.. left],
        };
        if (mountain is not null)
            text = new CustomLayout(Prefix + ".header.layers") { Layout = AppOverLayout.Instance, Children = [mountain.Measured(text, "text"), mountain.BesideText] };
        return new Surface(Prefix + ".header")
        {
            Axis = stacked ? "vertical" : "horizontal",
            Alignment = stacked ? "leading" : "top",
            Spacing = stacked ? LayoutMetrics.ItemGap : LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Children =
            [
                text,
                // Today's summary sits in a pill on the card surface.
                new Surface(Prefix + ".header.right")
                {
                    // Very large text: under each other, so that no word is cut.
                    Axis = style.TextScale > 1.6 ? "vertical" : "horizontal",
                    Spacing = LayoutMetrics.ItemGap,
                    Alignment = style.TextScale > 1.6 ? "leading" : "center",
                    PaddingTop = right.Count == 0 ? 0 : 8,
                    PaddingBottom = right.Count == 0 ? 0 : 8,
                    PaddingLeading = right.Count == 0 ? 0 : 14,
                    PaddingTrailing = right.Count == 0 ? 0 : 14,
                    CornerRadius = CardRadius,
                    FillLight = right.Count == 0 ? string.Empty : AppColors.Card.Light,
                    FillDark = right.Count == 0 ? string.Empty : AppColors.Card.Dark,
                    Children = [.. right],
                },
            ],
        };
    }

    // The words met beside an open ring and the words known beside a filled dot, as everywhere the app
    // draws a word, with the accuracy on the next line. A screen reader hears one sentence.
    private static Element WordCounts(AppStyle style, StudySummaryText summary, StudyMountainComponent? mountain)
    {
        const string key = Prefix + ".summary";
        var size = Math.Round(14 * style.TextScale);
        Element Measured(Element element, string part) => mountain?.Measured(element, part) ?? element;
        Element Count(string id, string value, bool filled) => Measured(new HStack(key + id)
        {
            Spacing = 6,
            Children =
            [
                new AppCircle(key + id + ".mark")
                {
                    Diameter = size,
                    FillLight = filled ? AppColors.Text.Light : string.Empty,
                    FillDark = filled ? AppColors.Text.Dark : string.Empty,
                    BorderLight = AppColors.Text.Light,
                    BorderDark = AppColors.Text.Dark,
                    BorderWidth = filled ? 0 : size * 0.2,
                    AccessibilityHidden = true,
                },
                style.Text(key + id + ".text", value, TextRole.Body1Strong),
            ],
        }, id[1..]);
        var lines = new List<Element>
        {
            AppFlowLayout.Make(key + ".counts", 16, 2, [Count(".met", summary.Met, false), Count(".known", summary.Known, true)]),
        };
        if (summary.Accuracy is { } accuracy)
            lines.Add(Measured(style.Text(key + ".accuracy", accuracy, TextRole.Body1, AppTextTone.Secondary), "accuracy"));
        return new VStack(key) { Alignment = HorizontalAlignment.Leading, Spacing = 2, Children = [.. lines] }
            .AccessibilityElement(AccessibilityChildBehavior.Ignore)
            .AccessibilityLabel(summary.Spoken)
            .AccessibilityIdentifier(key);
    }

    // The language heading; with another language to switch to or to add it is a menu that
    // switches. Large title, as in the design: it heads the whole board. The start view of a
    // language with nothing to study yet shows it too.
    internal static Element Language(AppController controller, AppStyle style, NativeDashboardState state)
    {
        var current = state.TargetLanguage ?? string.Empty;
        var name = AppController.LanguageName(current);
        var heading = style.Text(Prefix + ".language", name, TextRole.LargeTitle, heading: true);
        if (state.StudyLanguages.Length < 2 && state.AddableLanguages.IsDefaultOrEmpty)
            return heading;
        return new Menu(Prefix + ".language.menu")
        {
            Title = name,
            IsEnabled = !controller.IsBusy,
            AccessibilityText = $"{name}, {Text("Study_SwitchLanguage")}",
            Label =
            [
                new HStack(Prefix + ".language.label")
                {
                    Spacing = 6,
                    Children =
                    [
                        heading,
                        AppStyle.Glyph(Prefix + ".language.chevron", "chevron.down", AppColors.Text, size: 14),
                    ],
                },
            ],
            Children =
            [
                new Picker(Prefix + ".language.picker")
                {
                    Title = Text("Study_SwitchLanguage"),
                    Style = "inline",
                    Selection = current,
                    Options = [.. state.StudyLanguages.Select(language => new PickerOption
                    {
                        Value = language,
                        Title = AppController.LanguageName(language),
                    })],
                    Changed = controller.SwitchStudyLanguage,
                },
                // A language the learner does not study yet: choosing one makes it the
                // language being studied, the same way as the choices above.
                .. state.AddableLanguages.IsDefaultOrEmpty ? [] : new Element[]
                {
                    new Section(Prefix + ".language.add")
                    {
                        Title = Text(NativeStudyStart.AddLanguageKey),
                        Children = [.. state.AddableLanguages.Select(language =>
                            new ActionButton(Prefix + ".language.add." + language.ToLowerInvariant())
                            {
                                Title = AppController.LanguageName(language),
                                Symbol = "plus",
                                Action = () => controller.SwitchStudyLanguage(language),
                            })],
                    },
                },
            ],
        };
    }

    // ---- Focus column -------------------------------------------------------------------------

    private static IEnumerable<Element> FocusColumn(AppController controller, AppStyle style, NativeDashboardState state)
    {
        var guided = state.Mode == NativeDashboardMode.TodaysPlan;
        yield return guided ? GuidedExpanded(controller, style, state) : GuidedCollapsed(controller, style, state);
        if (state is { Phase: NativePhase.Ready, DailyReview.OffersQuickPass: true })
            yield return QuickPass(controller, style, state.DailyReview.Material.TodaysMisses.Length);
        yield return guided ? SelfStudyCollapsed(controller, style, state) : SelfStudyExpanded(controller, style, state);
        foreach (var card in AppIntroduction.Card(controller, IntroducedTab.Study, style))
            yield return card;
        if (Recent(controller, style, state) is { } recent)
            yield return recent;
    }

    // The plan is done and some of its words were missed: a short pass now, or not today.
    private static Element QuickPass(AppController controller, AppStyle style, int words)
    {
        var text = new DailyReviewText(Text);
        return InUse(NativeDailyReviewAccess.QuickCard,
        [
            style.Text(NativeDailyReviewAccess.QuickCard + ".title", text.Count("DailyReview_QuickTitle", words), TextRole.Body1Strong, heading: true),
            style.Text(NativeDailyReviewAccess.QuickCard + ".body", text["DailyReview_QuickBody"], TextRole.Body2, AppTextTone.Secondary),
            style.Button(NativeDailyReviewAccess.QuickStart, text["DailyReview_QuickStart"], controller.StartQuickPass, enabled: !controller.IsBusy, fullWidth: true),
            style.Button(NativeDailyReviewAccess.QuickNotToday, text["DailyReview_NotToday"], controller.DeclineQuickPass, AppButtonRole.Secondary,
                !controller.IsBusy, fullWidth: true),
        ]);
    }

    // ---- Recent list --------------------------------------------------------------------------

    /// <summary>
    /// Up to three Self study combinations studied before in this language, last used first,
    /// leaving out the current choice. A row's first resource leads; then "+N more", the skill
    /// and when it was last used. Tapping one makes it the Self study choice.
    /// </summary>
    private static Element? Recent(AppController controller, AppStyle style, NativeDashboardState state)
    {
        const string key = Prefix + ".recent";
        if (state.RecentSelfStudy.IsDefaultOrEmpty || state.ChooseOwn is not { } choice)
            return null;
        var current = choice.SelectedResourceIds.IsDefault ? [] : choice.SelectedResourceIds;
        var resourceTitles = (choice.Resources.IsDefault ? [] : choice.Resources)
            .ToDictionary(option => option.Id, option => option.Title, StringComparer.Ordinal);
        var rows = new List<Element>();
        foreach (var recent in state.RecentSelfStudy)
        {
            if (rows.Count == NativeDashboardPresenter.RecentShown)
                break;
            var isCurrent = recent.SkillId == choice.SelectedSkillId
                && recent.ResourceIds.Order(StringComparer.Ordinal).SequenceEqual(current.Order(StringComparer.Ordinal));
            if (isCurrent)
                continue;
            var titles = recent.ResourceIds.Where(resourceTitles.ContainsKey).Select(id => resourceTitles[id]).ToArray();
            var skill = SkillTitle(state, recent.SkillId);
            if (titles.Length == 0 && skill is null)
                continue;
            var parts = new List<string>();
            if (titles.Length > 1)
                parts.Add(Format("Study_MoreCount", titles.Length - 1));
            if (titles.Length > 0 && skill is not null)
                parts.Add(skill);
            parts.Add(LastUsed(recent.LastStudiedAt));
            var first = titles.Length > 0 ? titles[0] : skill!;
            var id = $"{key}.row.{Uri.EscapeDataString(recent.Id)}";
            var recentId = recent.Id;
            if (rows.Count > 0)
                rows.Add(new Divider(id + ".divider"));
            rows.Add(new ActionButton(id)
            {
                Style = "plain",
                IsEnabled = !controller.IsBusy,
                FlexibleWidth = true,
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                AccessibilityText = $"{first}, {string.Join(", ", parts)}",
                Action = () => controller.SelectRecentSelfStudy(recentId),
                Children =
                [
                    new Surface(id + ".lines")
                    {
                        Spacing = 2,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        PaddingTop = 4,
                        PaddingBottom = 4,
                        Children =
                        [
                            style.Text(id + ".title", first, TextRole.Body2Strong, lineLimit: 1),
                            style.Text(id + ".line", string.Join(" · ", parts), TextRole.Small, AppTextTone.Secondary, lineLimit: 1),
                        ],
                    },
                ],
            });
        }
        if (rows.Count == 0)
            return null;
        return new Surface(key)
        {
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children =
            [
                style.Text(key + ".label", Text("Study_Recent").ToUpper(CultureInfo.CurrentCulture),
                    TextRole.Caption1, AppTextTone.Secondary, heading: true),
                new Surface(key + ".card")
                {
                    Spacing = 4,
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    PaddingTop = 8,
                    PaddingBottom = 8,
                    PaddingLeading = LayoutMetrics.CardInset,
                    PaddingTrailing = LayoutMetrics.CardInset,
                    CornerRadius = CardRadius,
                    FillLight = AppColors.Card.Light,
                    FillDark = AppColors.Card.Dark,
                    Children = [.. rows],
                },
            ],
        };
    }

    // When a Recent combination was last used, on the learner's calendar.
    private static string LastUsed(DateTime studiedUtc)
    {
        var days = DateTime.Now.Date.Subtract(studiedUtc.ToLocalTime().Date).Days;
        return days switch
        {
            <= 0 => Text("Study_UsedToday"),
            1 => Text("Study_UsedYesterday"),
            < 7 => Format("Study_UsedDaysAgo", days),
            _ => studiedUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture),
        };
    }

    private static Surface InUse(string key, Element[] children) => new(key)
    {
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        FrameAlignment = "leading",
        PaddingTop = LayoutMetrics.CardInset,
        PaddingBottom = LayoutMetrics.CardInset,
        PaddingLeading = LayoutMetrics.CardInset,
        PaddingTrailing = LayoutMetrics.CardInset,
        CornerRadius = CardRadius,
        FillLight = AppColors.Elevated.Light,
        FillDark = AppColors.Elevated.Dark,
        ShadowColorLight = "#000000",
        ShadowOpacity = 0.08,
        ShadowRadius = 6,
        ShadowY = 2,
        Children = children,
    };

    private const string GuidedSymbol = "sparkles";
    private const string SelfStudySymbol = "person";

    // A collapsed focus card is one row on the card surface: the focus's symbol, its label in
    // small capitals over what it holds, and anything trailing. Tapping it puts that focus in use.
    private static ActionButton Collapsed(AppController controller, string key, string symbol, string label,
        string line, Element? trailing, NativeDashboardMode focus)
    {
        var style = controller.PageStyle;
        var lines = new Surface(key + ".lines")
        {
            Spacing = 2,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children =
            [
                style.Text(key + ".label", label.ToUpper(CultureInfo.CurrentCulture), TextRole.Caption1, AppTextTone.Secondary),
                style.Text(key + ".line", line, TextRole.Body2Strong, lineLimit: Stacks(style) ? 0 : 1),
            ],
        };
        var row = new List<Element> { lines };
        if (!Stacks(style))
            row.Insert(0, AppStyle.Glyph(key + ".symbol", symbol, AppColors.Secondary, imageScale: AppStyle.SourceImageScale));
        if (trailing is not null)
            row.Add(trailing);
        return new ActionButton(key)
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            FlexibleWidth = true,
            AccessibilityText = $"{label}, {line}",
            Action = () => controller.SelectStudyFocus(focus),
            Children =
            [
                new Surface(key + ".row")
                {
                    Axis = "horizontal",
                    Spacing = LayoutMetrics.PageGap,
                    Alignment = "center",
                    FlexibleWidth = true,
                    PaddingTop = 12,
                    PaddingBottom = 12,
                    PaddingLeading = LayoutMetrics.CardInset,
                    PaddingTrailing = LayoutMetrics.CardInset,
                    CornerRadius = CardRadius,
                    FillLight = AppColors.Card.Light,
                    FillDark = AppColors.Card.Dark,
                    Children = [.. row],
                },
            ],
        };
    }

    // Very large text: a row's pieces go under each other, in the column they are in.
    private static bool Stacks(AppStyle style) => NativeAdaptiveLayout.RowsStack(NativeAdaptiveLayout.StudyBoardSideBySide(style.ViewportWidth, style.TextScale)
        ? NativeAdaptiveLayout.StudyFocusColumnWidth : style.ViewportWidth, style.TextScale);

    private static Element FocusLabel(AppStyle style, string key, string symbol, string label) =>
        new Surface(key)
        {
            Axis = "horizontal",
            Spacing = 6,
            Alignment = "center",
            Children =
            [
                // Very large text has no room for the symbol: the label would break.
                .. Stacks(style) ? Array.Empty<Element>()
                    : [AppStyle.Glyph(key + ".symbol", symbol, AppColors.Text, imageScale: AppStyle.SourceImageScale)],
                style.Text(key + ".text", label.ToUpper(CultureInfo.CurrentCulture), TextRole.SmallStrong),
            ],
        };

    // A caption over a value, as the focus cards label their resource and skill.
    private static Element Captioned(AppStyle style, string key, string caption, params Element[] values) =>
        new Surface(key)
        {
            Spacing = 2,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children = [style.Text(key + ".caption", caption, TextRole.Caption1, AppTextTone.Secondary), .. values],
        };

    // The plan's skill as a control: it opens the skill's details in the card's sheet, as the
    // lightbulb opens why this plan.
    private static ActionButton SkillRow(AppController controller, string key, string caption, string skill,
        Element title) =>
        new(key)
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            FlexibleWidth = true,
            AccessibilityText = $"{caption}: {skill}",
            Action = controller.OpenSkillDetails,
            Children =
            [
                // The label is what a plain button hit-tests, so it carries the touch height and a
                // rectangle content shape (a frame alone does not widen the hit area).
                ((Element)new Surface(key + ".content")
                {
                    Axis = "horizontal",
                    Alignment = "center",
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    MinHeight = LayoutMetrics.MinimumTouchHeight,
                    Children =
                    [
                        new Surface(key + ".lines")
                        {
                            Spacing = 2,
                            FlexibleWidth = true,
                            FrameAlignment = "leading",
                            Children = [controller.PageStyle.Text(key + ".caption", caption, TextRole.Caption1, AppTextTone.Secondary), title],
                        },
                        AppStyle.Glyph(key + ".chevron", "chevron.right", AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                    ],
                }).ContentShape(Shape.Rectangle),
            ],
        };

    private static string? SkillTitle(NativeDashboardState state, string? skillId) =>
        SkillOption(state, skillId)?.Title;

    private static NativeChooseOwnOption? SkillOption(NativeDashboardState state, string? skillId) =>
        skillId is null ? null
        : state.ChooseOwn?.Skills is { IsDefault: false } skills
            ? skills.FirstOrDefault(option => option.Id == skillId)
            : null;

    private static string ResourceLine(ImmutableArray<string> titles, string? skill)
    {
        var parts = new List<string>();
        if (!titles.IsDefaultOrEmpty)
        {
            parts.Add(titles[0]);
            if (titles.Length > 1)
                parts.Add(Format("Study_MoreCount", titles.Length - 1));
        }
        if (!string.IsNullOrWhiteSpace(skill))
            parts.Add(skill);
        return string.Join(" · ", parts);
    }

    private static Element GuidedExpanded(AppController controller, AppStyle style, NativeDashboardState state)
    {
        const string key = Prefix + ".guided";
        var explanation = NativeStudyBoard.Explanation(state);
        var children = new List<Element>
        {
            new Surface(key + ".top")
            {
                Axis = "horizontal",
                Alignment = "center",
                FlexibleWidth = true,
                Children =
                [
                    FocusLabel(style, key + ".label", GuidedSymbol, Text("Study_Guided")),
                    new Spacer(key + ".top.spacer"),
                    new Surface(key + ".top.actions")
                    {
                        Axis = "horizontal",
                        Alignment = "center",
                        Spacing = LayoutMetrics.ItemGap,
                        Children = [.. ExplainButton(controller, explanation), .. PreviewButton(controller, state)],
                    },
                ],
            },
        };
        switch (state.Phase)
        {
            case NativePhase.Ready:
                var content = NativeStudyBoard.GuidedContent(state.Cards);
                var resource = new List<Element>();
                if (!content.ResourceTitles.IsDefaultOrEmpty)
                    resource.Add(style.Text(key + ".resource.title", content.ResourceTitles[0], TextRole.Body1Strong, lineLimit: 2));
                if (content.ResourceTitles.Length > 1)
                    resource.Add(style.Text(key + ".resource.more", Format("Study_MoreCount", content.ResourceTitles.Length - 1),
                        TextRole.Small, AppTextTone.Secondary));
                if (resource.Count > 0)
                    children.Add(Captioned(style, key + ".resource",
                        content.ResourceTitles.Length > 1
                            ? Format("Study_ResourcesCombined", content.ResourceTitles.Length) : Text("Study_Resource"),
                        [.. resource]));
                var stats = Combined(state, content.ResourceIds);
                var due = state.Cards.FirstOrDefault(card => card.Activity == SentenceStudio.Services.Progress.PlanActivityType.VocabularyReview)?.VocabDueCount;
                if (stats is not null)
                    children.Add(AppStyle.Bar(key + ".mastery", stats.Known, Math.Max(1, stats.Words), 6,
                        completion: true, Format("Study_ResourceStats", stats.MasteryPercent, stats.Words)));
                var measures = new List<string>();
                if (stats is not null)
                    measures.Add(Format("Study_ResourceStats", stats.MasteryPercent, stats.Words));
                if (StudyBoardRules.GuidedWords(Text, state.Narrative?.VocabInsight?.NewCount, state.Narrative?.VocabInsight?.ReviewCount, due) is { } words)
                    measures.Add(words);
                if (measures.Count > 0)
                    children.Add(style.Text(key + ".mastery.text", string.Join(" · ", measures), TextRole.Small, AppTextTone.Secondary));
                if (SkillTitle(state, content.SkillId) is { } skill)
                {
                    children.Add(new Divider(key + ".divider"));
                    var skillTitle = style.Text(key + ".skill.title", skill, TextRole.Body2Strong);
                    children.Add(SkillRow(controller, key + ".skill", Text("Study_Skill"), skill, skillTitle));
                }
                if (new DailyReviewText(Text).Guided(state.DailyReview) is { } reviewLine)
                    children.Add(Captioned(style, key + ".daily-review", Text("Activity_DailyReview"),
                        style.Text(key + ".daily-review.line", reviewLine, TextRole.Body2Strong)));
                if (state.RefusedCard is { } refused)
                    children.Add(style.Alert(key + ".refused", Format(NativeText.CardRefused,
                        refused.TitleKey is { } refusedKey ? Text(refusedKey) : refused.Title), NativeMessageKind.Warning, compact: true));
                break;
            case NativePhase.Idle or NativePhase.Loading:
                children.Add(new Progress(key + ".loading") { Title = string.Empty, AccessibilityText = Text("Common_Loading") });
                break;
            case NativePhase.Empty:
                children.Add(style.Text(key + ".empty", Text(state.ErrorKey ?? NativeText.NoPlan), TextRole.Small, AppTextTone.Secondary));
                children.Add(style.Button(key + ".generate", Text("Dashboard_GeneratePlan"), controller.GeneratePlan,
                    enabled: !controller.IsBusy, compact: true));
                break;
            case NativePhase.PendingSync:
                children.Add(style.Text(key + ".sync", Text("Native_SyncPending"), TextRole.Small, AppTextTone.Secondary));
                children.Add(style.Button(key + ".sync.retry", Text(NativeText.Retry), controller.GeneratePlan,
                    AppButtonRole.Secondary, !controller.IsBusy, compact: true));
                break;
            default:
                children.Add(style.Alert(key + ".error", DashboardSections.PlanErrorText(state.ErrorKey), NativeMessageKind.Error, compact: true));
                if (state.Phase == NativePhase.Error)
                    children.Add(style.Button(key + ".retry", Text(NativeText.Retry), controller.GeneratePlan,
                        AppButtonRole.Secondary, !controller.IsBusy, compact: true));
                break;
        }
        var card = InUse(key, [.. children]);
        var guidedSkill = state.Phase == NativePhase.Ready
            ? SkillOption(state, NativeStudyBoard.GuidedContent(state.Cards).SkillId) : null;
        if (explanation is null)
            controller.ForgetPlanExplanation();
        if (guidedSkill is null)
            controller.ForgetSkillDetails();
        if (explanation is null && guidedSkill is null)
            return card;
        // Why the plan holds what it does, or the plan's skill: a popover where the width allows,
        // else a short sheet. One sheet shows whichever the learner opened.
        return new Sheet(key + ".explain.sheet")
        {
            Destination = controller.PlanExplanationOpen && explanation is not null
                ? ExplanationPanel(controller, style, explanation)
                : controller.SkillDetailsOpen && guidedSkill is not null
                    ? SkillPanel(style, guidedSkill)
                    : null,
            Detents = "medium",
            DragIndicator = "visible",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    controller.ClosePlanExplanation();
            },
            Children = [card],
        };
    }

    private static IEnumerable<Element> ExplainButton(AppController controller, StudyPlanExplanation? explanation)
    {
        if (explanation is null)
            yield break;
        yield return new ActionButton(Prefix + ".guided.explain")
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            AccessibilityText = Text("Dashboard_ExplainPlan"),
            Action = controller.OpenPlanExplanation,
            Children = [HeaderGlyph(Prefix + ".guided.explain.symbol", "lightbulb")],
        };
    }

    private static Element ExplanationPanel(AppController controller, AppStyle style, StudyPlanExplanation explanation)
    {
        const string key = Prefix + ".guided.explain";
        var rows = new List<Element> { style.Text(key + ".title", Text("Dashboard_ExplainPlan"), TextRole.Body1Strong) };
        if (explanation.Rationale is { } rationale)
            rows.Add(style.Text(key + ".rationale", rationale, TextRole.Body2));
        if (explanation.Story is { } story)
            rows.Add(style.Text(key + ".story", story, TextRole.Body2));
        if (!explanation.FocusAreas.IsEmpty)
        {
            rows.Add(style.Text(key + ".areas.caption", Text("Dashboard_PlanFocusAreas"), TextRole.Caption1, AppTextTone.Secondary));
            for (var i = 0; i < explanation.FocusAreas.Length; i++)
                rows.Add(style.Text($"{key}.area.{i}", "• " + explanation.FocusAreas[i], TextRole.Body2));
        }
        if (!explanation.Resources.IsEmpty)
        {
            rows.Add(style.Text(key + ".resources.caption", Text("Dashboard_PlanWhyContent"), TextRole.Caption1, AppTextTone.Secondary));
            for (var i = 0; i < explanation.Resources.Length; i++)
                rows.Add(style.Text($"{key}.resource.{i}", explanation.Resources[i].Title + ": " + explanation.Resources[i].Reason,
                    TextRole.Body2));
        }
        return Panel(key, rows);
    }

    // The plan's skill: its title and description, in the same sheet as why this plan.
    private static Element SkillPanel(AppStyle style, NativeChooseOwnOption skill)
    {
        const string key = Prefix + ".guided.skill.details";
        var rows = new List<Element>
        {
            style.Text(key + ".caption", Text("Study_Skill"), TextRole.Caption1, AppTextTone.Secondary),
            style.Text(key + ".title", skill.Title, TextRole.Body1Strong),
        };
        rows.Add(string.IsNullOrWhiteSpace(skill.Description)
            ? style.Text(key + ".empty", Text("Study_SkillNoDescription"), TextRole.Body2, AppTextTone.Secondary)
            : style.Text(key + ".description", skill.Description.Trim(), TextRole.Body2));
        return Panel(key, rows);
    }

    private static Element Panel(string key, List<Element> rows)
    {
        return ((Element)new Scroll(key + ".panel")
        {
            Padding = 0,
            BackgroundLight = AppColors.Card.Light,
            BackgroundDark = AppColors.Card.Dark,
            Children = [new Surface(key + ".rows")
            {
                Spacing = 10,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                PaddingTop = 20,
                PaddingBottom = 16,
                PaddingLeading = 16,
                PaddingTrailing = 16,
                Children = [.. rows],
            }],
        }).PresentationCompactAdaptation(PresentationAdaptation.Popover);
    }

    // The plan's vocabulary preview, now an icon button on the Guided card.
    private static IEnumerable<Element> PreviewButton(AppController controller, NativeDashboardState state)
    {
        if (state.Phase != NativePhase.Ready || state.Narrative?.VocabInsight?.PreviewWords is not { Count: > 0 })
            yield break;
        yield return new ActionButton(Prefix + ".guided.preview")
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            AccessibilityText = Text("Dashboard_PreviewPlanVocabulary"),
            Action = controller.OpenFlashcardPreview,
            Children = [HeaderGlyph(Prefix + ".guided.preview.symbol", "square.stack")],
        };
    }

    // A plain button takes taps only on its label, and a frame outside it does not widen that, so
    // the header glyph is framed to the full touch target inside the button (as the activity
    // navigator's chevrons are).
    private static Element HeaderGlyph(string key, string symbol) =>
        ((Element)AppStyle.Glyph(key, symbol, AppColors.PrimaryText, size: 18))
            .Frame(minWidth: LayoutMetrics.MinimumTouchHeight, minHeight: LayoutMetrics.MinimumTouchHeight)
            .ContentShape(Shape.Rectangle);

    private static ActionButton GuidedCollapsed(AppController controller, AppStyle style, NativeDashboardState state)
    {
        var content = NativeStudyBoard.GuidedContent(state.Cards);
        var (done, total) = NativeStudyBoard.StepCount(state.Cards);
        Element? ring = total == 0 ? null : new Gauge(Prefix + ".guided.collapsed.ring")
        {
            Value = done,
            Minimum = 0,
            Maximum = total,
            Style = "ring",
            Size = 34 * Math.Max(1, style.TextScale),
            LineWidth = 3,
            ValueLabel = $"{done}/{total}",
            TintLight = AppColors.Success.Light,
            TintDark = AppColors.Success.Dark,
            AccessibilityText = Format("Study_PlanSteps", done, total),
        };
        return Collapsed(controller, Prefix + ".guided.collapsed", GuidedSymbol, Text("Study_Guided"),
            ResourceLine(content.ResourceTitles, SkillTitle(state, content.SkillId)), ring,
            NativeDashboardMode.TodaysPlan);
    }

    private static ResourceWordStats? Combined(NativeDashboardState state, ImmutableArray<string> ids)
    {
        if (ids.IsDefaultOrEmpty)
            return null;
        var found = ids.Where(state.ResourceStats.ContainsKey).Select(id => state.ResourceStats[id]).ToArray();
        return found.Length == 0 ? null : new(found.Sum(stat => stat.Words), found.Sum(stat => stat.Known));
    }

    private static Surface SelfStudyExpanded(AppController controller, AppStyle style, NativeDashboardState state)
    {
        const string key = Prefix + ".self";
        var children = new List<Element> { FocusLabel(style, key + ".label", SelfStudySymbol, Text("Study_SelfStudy")) };
        if (state.ChooseOwn is not { } choice)
        {
            children.Add(new Progress(key + ".loading") { Title = string.Empty, AccessibilityText = Text("Common_Loading") });
            return InUse(key, [.. children]);
        }
        if (choice.ErrorKey is { } error)
        {
            children.Add(style.InlineMessage(key + ".error", Text(error), NativeMessageKind.Error, Text, compact: true));
            children.Add(style.Button(key + ".retry", Text(NativeText.Retry), controller.RetryChooseOwn,
                AppButtonRole.Secondary, !controller.IsBusy, compact: true));
            return InUse(key, [.. children]);
        }
        var selected = choice.SelectedResourceIds.IsDefault ? [] : choice.SelectedResourceIds;
        var resources = (choice.Resources.IsDefault ? [] : choice.Resources)
            .Where(option => selected.Contains(option.Id, StringComparer.Ordinal)).ToArray();
        var resourceLines = new List<Element>();
        if (resources.Length == 0)
            resourceLines.Add(style.Text(key + ".resources.choose", Text("Study_ChooseResources"), TextRole.Body2Strong, AppTextTone.Primary));
        foreach (var resource in resources)
        {
            var id = $"{key}.resource.{Uri.EscapeDataString(resource.Id)}";
            resourceLines.Add(style.Text(id + ".title", resource.Title, TextRole.Body2Strong, lineLimit: 2));
            if (state.ResourceStats.TryGetValue(resource.Id, out var stats))
                resourceLines.Add(style.Text(id + ".stats", Format("Study_ResourceStats", stats.MasteryPercent, stats.Words),
                    TextRole.Small, AppTextTone.Secondary));
        }
        if (resources.Length > 1 && Combined(state, [.. resources.Select(resource => resource.Id)]) is { } combined)
            resourceLines.Add(style.Text(key + ".resources.combined", Format("Study_CombinedStats", combined.MasteryPercent, combined.Words),
                TextRole.SmallStrong, AppTextTone.Success));
        if (state.ResourceStatsErrorKey is { } countsError)
            resourceLines.Add(style.Text(key + ".counts-error", Text(countsError), TextRole.Small, AppTextTone.Secondary));
        children.Add(Row(controller, key + ".resources",
            resources.Length > 1 ? Format("Study_ResourcesCombined", resources.Length) : Text("Study_Resource"),
            resourceLines, () => controller.OpenChooseOwnSelector("resources")));
        var skill = SkillTitle(state, choice.SelectedSkillId);
        children.Add(Row(controller, key + ".skill", Text("Study_Skill"),
            [skill is null
                ? style.Text(key + ".skill.choose", Text("Study_ChooseSkill"), TextRole.Body2Strong, AppTextTone.Primary)
                : style.Text(key + ".skill.title", skill, TextRole.Body2Strong)],
            () => controller.OpenChooseOwnSelector("skill")));
        return InUse(key, [.. children]);
    }

    // A row of the Self study card: its heading over what is chosen, opening the chooser.
    private static ActionButton Row(AppController controller, string key, string heading, List<Element> lines, Action open)
    {
        var style = controller.PageStyle;
        return new ActionButton(key)
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            FlexibleWidth = true,
            AccessibilityText = heading,
            Action = open,
            Children =
            [
                new Surface(key + ".content")
                {
                    Axis = "horizontal",
                    Alignment = "center",
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    PaddingTop = 6,
                    PaddingBottom = 6,
                    Children =
                    [
                        new Surface(key + ".lines")
                        {
                            Spacing = 2,
                            FlexibleWidth = true,
                            FrameAlignment = "leading",
                            Children = [style.Text(key + ".heading", heading, TextRole.Caption1, AppTextTone.Secondary), .. lines],
                        },
                        AppStyle.Glyph(key + ".chevron", "chevron.right", AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                    ],
                },
            ],
        };
    }

    private static ActionButton SelfStudyCollapsed(AppController controller, AppStyle style, NativeDashboardState state)
    {
        var choice = state.ChooseOwn;
        var selected = choice?.SelectedResourceIds is { IsDefault: false } ids ? ids : [];
        var titles = (choice?.Resources is { IsDefault: false } all ? all : [])
            .Where(option => selected.Contains(option.Id, StringComparer.Ordinal)).Select(option => option.Title).ToImmutableArray();
        var skill = SkillTitle(state, choice?.SelectedSkillId);
        var line = titles.IsEmpty && skill is null ? Text("Study_ChooseWhatToStudy") : ResourceLine(titles, skill);
        return Collapsed(controller, Prefix + ".self.collapsed", SelfStudySymbol, Text("Study_SelfStudy"), line, null,
            NativeDashboardMode.ChooseOwn);
    }

    // ---- What to read or watch ----------------------------------------------------------------

    /// <summary>
    /// The learner's resources that work for Reading or Video Watching, newest first, when none that was
    /// chosen does. A row starts the activity with it.
    /// </summary>
    internal static Element ResourcePickerPage(AppController controller, AppController.ResourcePick picker)
    {
        const string key = Prefix + ".resource";
        var style = controller.PageStyle;
        var reads = picker.Route == NativeActivityCatalog.Reading;
        var (title, none) = ActivityResources.Keys(picker.Route);
        var shown = ActivityResources.Found(picker.Offered, picker.Search);
        var rows = new List<Element>();
        if (shown.IsEmpty)
            rows.Add(style.Text(key + ".empty", Text(picker.Offered.IsEmpty ? none : "Study_NoneFound"), TextRole.Body2, AppTextTone.Secondary));
        foreach (var option in shown)
        {
            var id = $"{key}.option.{Uri.EscapeDataString(option.ResourceId)}";
            var added = Format("Study_VideoAdded", option.AddedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
            var resourceId = option.ResourceId;
            rows.Add(new ActionButton(id)
            {
                Style = "plain",
                FlexibleWidth = true,
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                AccessibilityText = $"{option.Title}, {added}",
                Action = () => controller.PickResource(resourceId),
                Children =
                [
                    // The whole row is the button, not its text alone.
                    new VStack(id + ".whole") { Children = [new Surface(id + ".row")
                    {
                        Axis = "horizontal",
                        Alignment = "center",
                        Spacing = LayoutMetrics.ItemGap,
                        FlexibleWidth = true,
                        Children =
                        [
                            AppStyle.Glyph(id + ".symbol", reads ? "doc.text" : "play.rectangle", AppColors.Secondary, imageScale: AppStyle.SourceImageScale),
                            new Surface(id + ".lines")
                            {
                                Spacing = 2,
                                FlexibleWidth = true,
                                FrameAlignment = "leading",
                                Children =
                                [
                                    style.Text(id + ".title", option.Title, TextRole.Body2Strong, lineLimit: 2),
                                    style.Text(id + ".added", added, TextRole.Small, AppTextTone.Secondary),
                                ],
                            },
                        ],
                    }] }.Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight).ContentShape(Shape.Rectangle),
                ],
            });
        }
        return new Toolbar(key + ".toolbar")
        {
            Children =
            [
                picker.Offered.IsEmpty && controller.MaterialFor(picker, picker.Route) is { Adding: { } adding } ? MaterialPage.For(controller, Text(reads ? "Activity_Reading" : "Activity_VideoWatching"), adding) : new Form(key + ".screen")
                {
                    Title = Text(title),
                    TitleDisplayMode = "inline",
                    SearchEnabled = picker.Offered.Length >= ActivityResources.SearchFrom,
                    SearchText = picker.Search,
                    SearchPrompt = Text("Study_SearchResources"),
                    SearchChanged = controller.SearchResources,
                    BackgroundLight = AppColors.Page.Light,
                    BackgroundDark = AppColors.Page.Dark,
                    RowBackgroundLight = AppColors.Page.Light,
                    RowBackgroundDark = AppColors.Page.Dark,
                    Children = [new Section(key + ".rows") { Children = [.. rows] }],
                },
                new ToolbarItem(key + ".cancel.item")
                {
                    Placement = "cancellationAction",
                    Children =
                    [
                        new ActionButton(key + ".cancel")
                        {
                            Title = Text("Common_Cancel"),
                            Action = controller.DismissResourcePicker,
                        },
                    ],
                },
            ],
        };
    }

    // ---- Activities card ----------------------------------------------------------------------

    private static Surface ActivitiesCard(AppController controller, AppStyle style, NativeDashboardState state)
    {
        const string key = Prefix + ".activities";
        var focus = state.Mode;
        var guided = focus == NativeDashboardMode.TodaysPlan;
        var marks = guided && state.Phase == NativePhase.Ready
            ? NativeStudyBoard.Marks(state.Cards)
            : ImmutableDictionary<string, NativePlanMark>.Empty;
        var headerChildren = new List<Element>
        {
            style.Text(key + ".title", Text("Dashboard_Activities"), Stacks(style) ? TextRole.Body1Bold : TextRole.Title3, heading: true),
            new Spacer(key + ".header.spacer"),
        };
        Element? left = null;
        if (guided && state.Phase == NativePhase.Ready && !state.Cards.IsDefaultOrEmpty)
        {
            var remaining = NativeStudyBoard.RemainingMinutes(state.Cards);
            left = style.Text(key + ".remaining", remaining == 0
                ? Text("Study_PlanComplete") : Format("Study_MinutesToGo", remaining), TextRole.Small, AppTextTone.Secondary);
            if (!Stacks(style))
                headerChildren.Add(left);
        }
        headerChildren.Add(FilterMenu(controller, focus));
        var children = new List<Element>
        {
            new Surface(key + ".header")
            {
                Axis = "horizontal",
                Alignment = "center",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Children = [.. headerChildren],
            },
        };
        if (left is not null && Stacks(style))
            children.Add(left);
        if (controller.GuidedLaunchErrorKey is { } launchError)
            children.Add(style.Alert(key + ".launch-error", Text(launchError), NativeMessageKind.Warning, compact: true));
        var tiles = NativeStudyBoard.Visible(controller.StudyFilter, focus, marks, state.TargetLanguage);
        var columns = NativeAdaptiveLayout.StudyTileColumns(style.ViewportWidth, style.TextScale);
        var inset = NativeAdaptiveLayout.StudyBoardSideBySide(style.ViewportWidth, style.TextScale) ? LayoutMetrics.PageGap : LayoutMetrics.CardInset;
        children.Add(new VGrid(key + ".grid")
        {
            Columns = columns,
            Spacing = LayoutMetrics.ItemGap,
            RowSpacing = LayoutMetrics.ItemGap,
            Children = [.. tiles.Select(tile => Tile(controller, style, state, tile, marks, columns))],
        });
        return new Surface(key)
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            PaddingTop = inset,
            PaddingBottom = inset,
            PaddingLeading = inset,
            PaddingTrailing = inset,
            CornerRadius = CardRadius,
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children = [.. children],
        };
    }

    private static string FilterTitle(NativeStudyFilter filter) => Text(filter switch
    {
        NativeStudyFilter.TodaysPlan => "Study_FilterPlan",
        NativeStudyFilter.Recognize => "Study_GroupRecognize",
        NativeStudyFilter.Understand => "Study_GroupUnderstand",
        NativeStudyFilter.Build => "Study_GroupBuild",
        NativeStudyFilter.Express => "Study_GroupExpress",
        _ => "Study_FilterAll",
    });

    // A system menu holding a one-choice picker: the icon at rest, the filter's name when one is on.
    private static Menu FilterMenu(AppController controller, NativeDashboardMode focus)
    {
        var current = NativeStudyBoard.Effective(controller.StudyFilter, focus);
        var on = current != NativeStudyFilter.All;
        return new Menu(Prefix + ".activities.filter")
        {
            Title = on ? FilterTitle(current) : Text("Study_Filter"),
            Symbol = "line.3.horizontal.decrease",
            IconOnly = !on,
            AccessibilityText = $"{Text("Study_Filter")}, {FilterTitle(current)}",
            Children =
            [
                new Picker(Prefix + ".activities.filter.picker")
                {
                    Title = Text("Study_Filter"),
                    Style = "inline",
                    Selection = current.ToString(),
                    Options = [.. NativeStudyBoard.Filters(focus).Select(filter => new PickerOption
                    {
                        Value = filter.ToString(),
                        Title = FilterTitle(filter),
                    })],
                    Changed = value =>
                    {
                        if (Enum.TryParse<NativeStudyFilter>(value, out var chosen))
                            controller.SetStudyFilter(chosen);
                    },
                },
            ],
        };
    }

    private static string Symbol(string route) => route switch
    {
        NativeStudyBoard.QuizRoute => "checklist",
        NativeActivityCatalog.VocabularyMatching => "square.grid.3x3",
        NativeActivityCatalog.MinimalPairs => "ear",
        NativeActivityCatalog.Reading => "book",
        NativeActivityCatalog.VideoWatching => "play.rectangle",
        NativeActivityCatalog.Cloze => "puzzlepiece",
        NativeActivityCatalog.Translation => "character.book.closed",
        NativeActivityCatalog.HowDoYouSay => "bubble.left",
        NativeActivityCatalog.WordAssociation => "lightbulb",
        NativeActivityCatalog.Writing => "square.and.pencil",
        NativeActivityCatalog.Diary => "book.pages",
        NativeActivityCatalog.Shadowing => "waveform",
        NativeActivityCatalog.Conversation => "bubble.left.and.bubble.right",
        NativeActivityCatalog.Scene => "photo",
        NativeActivityCatalog.NumberDrill => "number",
        NativeActivityCatalog.DailyReview => "arrow.triangle.2.circlepath",
        NativeActivityCatalog.Conjugation => "arrow.triangle.branch",
        _ => "circle",
    };

    private const double MarkSize = 30;

    // A plan step: its number in a ring, filled from the bottom as far as it is done, and solid when it is.
    private static Element StepMark(AppStyle style, string id, NativePlanMark mark)
    {
        var size = MarkSize * Math.Max(1, style.TextScale);
        var tint = mark.IsExtra ? AppColors.Tertiary : AppColors.Success;
        var fraction = Math.Clamp(mark.Fraction, 0, 1);
        var done = mark.IsDone;
        Element circle = new AppCircle(id)
        {
            Diameter = size,
            FillLight = done ? tint.Light : string.Empty,
            FillDark = done ? tint.Dark : string.Empty,
            BorderLight = tint.Light,
            BorderDark = tint.Dark,
            BorderWidth = 3,
            Children = [style.Text(id + ".number", mark.Step.ToString(CultureInfo.CurrentCulture), TextRole.Body1Bold,
                color: !done ? AppColors.Text : mark.IsExtra ? AppColors.Page : style.Appearance.OnSuccess)],
        };
        if (!done && fraction > 0 && tint.ToColor() is var level)
            circle = circle.Background(Shape.Circle.Fill(new LinearGradient(new GradientStop[]
                { new(level.Opacity(0.35), 0), new(level.Opacity(0.35), fraction), new(level.Opacity(0), fraction), new(level.Opacity(0), 1) },
                UnitPoint.Bottom, UnitPoint.Top)));
        return circle;
    }

    private static ActionButton Tile(AppController controller, AppStyle style, NativeDashboardState state,
        NativeStudyTile tile, ImmutableDictionary<string, NativePlanMark> marks, int columns)
    {
        var id = $"{Prefix}.tile.{tile.Route}";
        var name = Text(tile.LabelKey);
        marks.TryGetValue(tile.Route, out var mark);
        var guidedContent = state.Phase == NativePhase.Ready ? NativeStudyBoard.GuidedContent(state.Cards) : NativeGuidedContent.None;
        var available = NativeStudyBoard.IsAvailable(tile, state.Mode, state.ChooseOwn, marks, guidedContent)
            && (mark is not null || state.Mode == NativeDashboardMode.ChooseOwn
                ? DashboardChooseOwn.CanLaunch(tile.Route)
                : AppController.CanLaunchOutsidePlan(tile.Route));
        // The icon at the top leading corner and, for a plan step, its mark across from it. The
        // mark's number and fill say which step is next and which are done, so the tile carries
        // no Next, Resume or Done words.
        var scale = Math.Max(1, style.TextScale);
        var top = new List<Element>
        {
            AppStyle.Glyph(id + ".symbol", Symbol(tile.Route), AppColors.Text, size: 22),
            new Spacer(id + ".top.spacer"),
        };
        if (mark is not null)
            top.Add(StepMark(style, id + ".ring", mark).Opacity(mark is { IsExtra: true, IsDone: false } ? 0.45 : 1));
        var body = new List<Element>
        {
            new Surface(id + ".top")
            {
                Axis = "horizontal",
                Alignment = "center",
                FlexibleWidth = true,
                MinHeight = columns == 1 ? 0 : MarkSize * scale,
                PaddingTrailing = 8,
                Children = [.. top],
            },
            style.Text(id + ".title", name, mark is null ? TextRole.Body2 : TextRole.Body2Strong, lineLimit: 2),
        };
        // A plan step not yet done shows its planned minutes. (An if, not a conditional
        // expression: a null StyledText would go through its implicit conversion to Element.)
        // A tile's own line: how many words come back, never which. It takes the minutes' place, so the
        // tile stays as tall as the others in its row.
        var line = tile.Route == NativeActivityCatalog.DailyReview ? new DailyReviewText(Text).Tile(state.DailyReview) : null;
        if (line is not null)
            body.Add(style.Text(id + ".line", line, TextRole.Small, AppTextTone.Secondary));
        else if (mark is { IsDone: false })
            body.Add(style.Text(id + ".status", Format("Study_Minutes", mark.Card.EstimatedMinutes), TextRole.Small, AppTextTone.Secondary));
        var spoken = new List<string> { name };
        if (mark is not null)
        {
            spoken.Add(mark.IsExtra ? Format("Study_ExtraStepSpoken", mark.Step)
                : Format("Study_StepState", mark.Step, NativeStudyBoard.StepCount(state.Cards).Total, (int)Math.Round(mark.Fraction * 100)));
            if (mark.IsNext)
                // A tile whose own line says Resume does not say it twice.
                spoken.Add(Text(mark.IsResume && line is null ? "Study_Resume" : "Study_Next"));
            if (mark.IsDone)
                spoken.Add(Text("Study_Done"));
        }
        if (line is not null)
            spoken.Add(line);
        if (!available && state.Mode == NativeDashboardMode.ChooseOwn && tile.UsesFocusContent)
            spoken.Add(Text("Study_Unavailable"));
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = available && !controller.IsBusy,
            DisabledOpacity = 0.45,
            FlexibleWidth = true,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            AccessibilityText = string.Join(", ", spoken),
            Action = () => controller.LaunchStudyTile(tile.Route),
            Children =
            [
                new Surface(id + ".card")
                {
                    Spacing = 6,
                    FlexibleWidth = true,
                    // One height for every tile, so a row lines up whether a tile carries a plan
                    // mark, a one-line or two-line name, and a status line or none. In one or two
                    // columns a name keeps to one line, or has no status line; alone in its row a tile is
                    // as tall as it needs.
                    FrameAlignment = "topLeading",
                    MinHeight = columns == 1 ? 0 : Math.Ceiling((columns > 2 ? 130 : 108) * scale),
                    PaddingTop = 10,
                    PaddingBottom = 10,
                    PaddingLeading = 10,
                    // Narrow, so that the longest word of a name stays whole.
                    PaddingTrailing = 2,
                    CornerRadius = 12,
                    FillLight = AppColors.Tile.Light,
                    FillDark = AppColors.Tile.Dark,
                    Children = [.. body],
                },
            ],
        };
    }
}
