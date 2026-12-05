using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services.Progress;
using Views = Microsoft.SwiftUI.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Dashboard;

internal static class PlanInsightView
{
    internal static void Add(
        List<SwiftView> items, NativeDashboardState state,
        bool insightExpanded, Action toggleInsight, SourceUiStyle style,
        Func<string, string> text, Action<string>? openResource = null,
        Action? previewPlanVocabulary = null)
    {
        if (state.Narrative is { } narrative)
        {
            var insightHeader = Views.HStack(
                Views.Image("lightbulb")
                    .WithForegroundColor(style.Appearance.PrimaryText.Light,
                        style.Appearance.PrimaryText.Dark),
                style.Text(Views.Text(text("Dashboard_TodaysInsight")),
                    SourceTextRole.Body2)
                    .WithFlexibleWidth(),
                Views.Image(insightExpanded ? "chevron.up" : "chevron.down")
                    .WithAccessibilityLabel(text(insightExpanded
                        ? "Dashboard_InsightExpanded"
                        : "Dashboard_InsightCollapsed"))
                    .WithAccessibilityIdentifier("native.plan.insight.chevron"))
                .WithFlexibleWidth()
                .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight);
            insightHeader.Spacing = SourceUiLayout.ItemGap;
            var insight = new List<SwiftView>
            {
                Views.Button(insightHeader, toggleInsight)
                    .WithButtonStyle(SwiftButtonStyle.Plain)
                    .WithFlexibleWidth()
                    .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight)
                    .WithAccessibilityIdentifier("native.plan.insight.toggle"),
            };
            if (insightExpanded)
            {
                if (!string.IsNullOrWhiteSpace(narrative.Story))
                    insight.Add(style.Text(Views.Text(narrative.Story),
                            SourceTextRole.Body2)
                        .WithAccessibilityIdentifier("native.plan.insight.story"));
                foreach (var resource in narrative.Resources)
                {
                    if (string.IsNullOrWhiteSpace(resource.Title))
                        continue;
                    var title = Views.HStack(
                            Views.Image(ResourceSymbol(resource.MediaType))
                                .WithForegroundColor(
                                    style.Appearance.PrimaryText.Light,
                                    style.Appearance.PrimaryText.Dark),
                            style.Text(Views.Text(resource.Title),
                                SourceTextRole.Body2Strong,
                                SourceTextTone.Primary));
                    title.Spacing = SourceUiLayout.ItemGap;
                    var resourceId = resource.Id;
                    var link = Views.Button(title, () =>
                        {
                            if (openResource is not null
                                && !string.IsNullOrWhiteSpace(resourceId))
                                openResource(resourceId);
                        })
                        .WithButtonStyle(SwiftButtonStyle.Plain)
                        .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight)
                        .WithAccessibilityLabel(resource.Title)
                        .WithAccessibilityIdentifier(
                            $"native.plan.insight.resource.{Uri.EscapeDataString(resourceId)}");
                    link.IsEnabled = openResource is not null
                        && !string.IsNullOrWhiteSpace(resourceId);
                    insight.Add(link);
                    if (!string.IsNullOrWhiteSpace(resource.SelectionReason))
                        insight.Add(style.Text(Views.Text(resource.SelectionReason),
                                SourceTextRole.Small, SourceTextTone.Secondary)
                            .WithAccessibilityIdentifier(
                                "native.plan.insight.resource.reason"));
                }
                if (narrative.VocabInsight is { } vocab)
                {
                    insight.Add(style.Text(Views.Text(string.Join(" · ",
                    [
                        $"{vocab.NewCount} {text("Dashboard_InsightNew")}",
                        $"{vocab.ReviewCount} {text("Dashboard_InsightReview")}",
                        $"{vocab.TotalDue} {text("Dashboard_InsightTotalDue")}",
                    ])), SourceTextRole.SmallStrong)
                        .WithAccessibilityIdentifier("native.plan.insight.vocab"));
                    if (vocab.AverageMastery > 0)
                        insight.Add(style.Text(Views.Text(string.Format(
                            CultureInfo.CurrentCulture,
                            text("Dashboard_InsightMastery"),
                            (vocab.AverageMastery * 100).ToString("F0",
                                CultureInfo.CurrentCulture))),
                            SourceTextRole.Small, SourceTextTone.Secondary));
                    if (vocab.PreviewWords.Count > 0)
                    {
                        // Source OpenFlashcardActivity: Flashcard Preview for the plan date.
                        var preview = style.OutlineButton(
                                Views.HStack(Views.Image("square.stack"),
                                    Views.Text(text("Dashboard_PreviewPlanVocabulary"))),
                                () => previewPlanVocabulary?.Invoke())
                            .WithAccessibilityLabel(text("Dashboard_PreviewPlanVocabulary"))
                            .WithAccessibilityIdentifier(
                                "native.plan.insight.preview");
                        preview.IsEnabled = previewPlanVocabulary is not null;
                        insight.Add(preview);
                    }
                    if (!state.StrugglingCategories.IsEmpty)
                        insight.Add(CategoryRow(
                            state.StrugglingCategories,
                            text("Dashboard_StrugglingWith"),
                            "native.plan.insight.struggling",
                            style, CategoryKind.Struggling));
                    if (!state.NewCategories.IsEmpty)
                        insight.Add(CategoryRow(
                            state.NewCategories,
                            text("Dashboard_NewToYou"),
                            "native.plan.insight.new",
                            style, CategoryKind.New));
                    // The source tier is green badges only; the heading keeps the
                    // tier from being conveyed by color alone (AGENTS.md).
                    if (!state.DoingWellCategories.IsEmpty)
                        insight.Add(CategoryRow(
                            state.DoingWellCategories,
                            text("Dashboard_DoingWellWith"),
                            "native.plan.insight.doingwell",
                            style, CategoryKind.DoingWell));
                    if (!string.IsNullOrWhiteSpace(vocab.PatternInsight))
                    {
                        var pattern = Views.HStack(
                            Views.Image("lightbulb"),
                            style.Text(Views.Text(vocab.PatternInsight),
                                    SourceTextRole.Small)
                                .WithForegroundColor(
                                    style.Appearance.InfoAlertText.Light,
                                    style.Appearance.InfoAlertText.Dark));
                        pattern.Spacing = 4;
                        insight.Add(style.InfoAlert(pattern, compact: true)
                            .WithAccessibilityIdentifier(
                                "native.plan.insight.pattern"));
                    }
                    // Each is a stored term: shown without the white space it was stored
                    // with, which SwiftUI would draw in the middle of the list (issue 481).
                    var sampleTerms = NativeShownTerm.Listed(vocab.SampleStrugglingWords);
                    if (sampleTerms.Count > 0)
                    {
                        var hasStruggling = !state.StrugglingCategories.IsEmpty;
                        var sampleWords = Views.HStack(
                            Views.Image(hasStruggling
                                    ? "arrow.turn.down.right" : "sparkles")
                                .WithForegroundColor(
                                    style.Appearance.SecondaryText.Light,
                                    style.Appearance.SecondaryText.Dark),
                            style.Text(Views.Text(string.Format(
                                CultureInfo.CurrentCulture,
                                text(hasStruggling
                                    ? "Dashboard_WordsToReview"
                                    : "Dashboard_WordsToDiscover"),
                                string.Join(", ", sampleTerms))),
                                SourceTextRole.Small, SourceTextTone.Secondary))
                            .WithAccessibilityIdentifier(
                                "native.plan.insight.sample-words");
                        sampleWords.Spacing = SourceUiLayout.ItemGap;
                        insight.Add(sampleWords);
                    }
                }
                if (narrative.FocusAreas.Count > 0)
                {
                    insight.Add(style.Text(Views.Text(text("Dashboard_FocusAreas")),
                            SourceTextRole.Body2Strong)
                        .WithAccessibilityIdentifier("native.plan.insight.focus.title"));
                    foreach (var area in narrative.FocusAreas)
                        insight.Add(style.Text(Views.Text($"\u2022 {area}"),
                            SourceTextRole.Small));
                }
            }
            var insightPanel = Views.VStack(insight.ToArray())
                .WithPadding(SourceUiLayout.CardInset);
            insightPanel.Spacing = SourceUiLayout.PageGap;
            items.Add(style.Card(insightPanel));
        }
        else if (!string.IsNullOrWhiteSpace(state.Rationale))
        {
            var rationale = new List<SwiftView>();
            var names = state.Cards.Select(card => card.ResourceTitle)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (names.Length > 0)
                rationale.Add(style.Text(Views.Text(string.Join(", ", names)),
                    SourceTextRole.Small, SourceTextTone.Secondary));
            rationale.Add(style.Text(Views.Text(state.Rationale),
                SourceTextRole.Small, SourceTextTone.Secondary));
            var fallback = Views.VStack(rationale.ToArray())
                .WithPadding(SourceUiLayout.CardInset)
                .WithAccessibilityIdentifier("native.plan.rationale");
            fallback.Spacing = SourceUiLayout.ItemGap;
            items.Add(style.Card(fallback));
        }

    }

    private enum CategoryKind { Struggling, New, DoingWell }

    private static SwiftView CategoryRow(
        ImmutableArray<TagInsightDto> categories,
        string heading, string identifier, SourceUiStyle style,
        CategoryKind kind)
    {
        var fill = kind switch
        {
            CategoryKind.Struggling => style.Appearance.Warning,
            CategoryKind.New => style.Appearance.BootstrapSecondary,
            _ => style.Appearance.Success
        };
        var foreground = kind switch
        {
            CategoryKind.Struggling => new SourceColorPair("#212529", "#212529"),
            CategoryKind.New => style.Appearance.OnBootstrapSecondary,
            _ => new SourceColorPair("#FFFFFF", "#FFFFFF")
        };
        var pills = categories.Select(category =>
        {
            var title = kind == CategoryKind.New
                ? category.Tag
                : $"{category.Tag} ({category.AverageAccuracy:P0})";
            return style.Text(Views.Text(title), SourceTextRole.BadgeSmall)
                .WithForegroundColor(foreground.Light, foreground.Dark)
                .WithPadding(5, 9, 5, 9)
                .WithRoundedSurface(fill.Light, fill.Dark,
                    style.Appearance.BootstrapRadius);
        }).ToArray();
        var grid = Views.LazyVGrid(style.ViewportWidth < 768 ? 2 : 3, pills);
        grid.Spacing = SourceUiLayout.ItemGap;
        var group = Views.VStack(
            Views.HStack(
                Views.Image(kind switch
                    {
                        CategoryKind.Struggling => "exclamationmark.triangle",
                        CategoryKind.New => "sparkles",
                        _ => "checkmark.circle"
                    })
                    .WithForegroundColor(style.Appearance.SecondaryText.Light,
                        style.Appearance.SecondaryText.Dark),
                style.Text(Views.Text(heading),
                    SourceTextRole.Small, SourceTextTone.Secondary)),
            grid);
        group.Spacing = SourceUiLayout.ItemGap;
        return group.WithAccessibilityIdentifier(identifier);
    }

    private static string ResourceSymbol(string mediaType) => mediaType switch
    {
        "Video" => "video",
        "Podcast" => "mic",
        "Text" => "text.book.closed",
        "Vocabulary List" => "list.bullet",
        _ => "book"
    };

}
