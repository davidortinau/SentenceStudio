using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

// Source DashboardLearningProgressView (Features/Dashboard/DashboardLearningProgressView.cs): the
// Vocabulary statistics and Numbers mastery sections under the plan or Choose My Own. The data is
// the shared NativeDashboardPresenter state (owner-scoped, loaded with the plan). Texts and IDs
// match the old head.
internal static class DashboardStatistics
{
    // SwiftUI DynamicTypeSize.xLarge (AppStyle.DynamicTypeIndex order).
    private const int XLargeDynamicType = 4;

    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    private static string NumberContextSymbol(string context) => context switch
    {
        "Time" => "clock",
        "Counting" => "cup.and.saucer",
        "Age" => "birthday.cake",
        _ => "number",
    };

    internal static IEnumerable<Element> Sections(AppController controller)
    {
        var style = controller.Style;
        var state = controller.Dashboard;
        yield return style.Text("native.dashboard.vocab.title", Text("Dashboard_VocabularyHeader"),
            TextRole.Title2, heading: true);
        // Source :33-55: its own loading state; loaded statistics stay when only the plan fails;
        // a load that failed before they were read shows that error, not "no vocabulary".
        if (state.StatisticsLoading)
        {
            yield return new Progress("native.dashboard.vocab.spinner") { Title = string.Empty,
                AccessibilityText = Text("Common_Loading") };
            yield return style.Text("native.dashboard.vocab.loading", Text("Common_Loading"), TextRole.Body1,
                AppTextTone.Secondary);
        }
        else if (state.VocabSummary is { } summary)
        {
            foreach (var element in VocabularySummary(style, summary))
                yield return element;
        }
        else if (NativeDashboardPresenter.VocabularySectionErrorKey(state) is { } vocabError)
            yield return style.InlineMessage("native.dashboard.vocab.error",
                DashboardSections.PlanErrorText(vocabError), NativeMessageKind.Error, Text);
        else
            yield return style.Card("native.dashboard.vocab.empty",
            [
                style.Text("native.dashboard.vocab.empty.text", Text("Dashboard_NoVocabData"), TextRole.Body1,
                    AppTextTone.Secondary),
            ], padding: LayoutMetrics.LargeCardInset);

        // Source :57-59: number mastery is Korean-only; other target languages omit it.
        if (!state.NumbersApplicable && state.NumberErrorKey is null)
            yield break;
        yield return new Surface("native.dashboard.numbers.title")
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap,
            Children =
            [
                AppStyle.Glyph("native.dashboard.numbers.title.symbol", "number", AppColors.Text,
                    imageScale: AppStyle.SourceImageScale),
                style.Text("native.dashboard.numbers.title.text", Text("NativeDashboard_NumbersMastery"),
                    TextRole.Title2, heading: true),
            ],
        };
        if (state.StatisticsLoading)
        {
            yield return new Progress("native.dashboard.numbers.spinner") { Title = string.Empty,
                AccessibilityText = Text("Common_Loading") };
            yield return style.Text("native.dashboard.numbers.loading", Text("Common_Loading"), TextRole.Body1,
                AppTextTone.Secondary);
            yield break;
        }
        if (state.NumberErrorKey is { } errorKey)
        {
            yield return style.InlineMessage("native.dashboard.numbers.error", Text(errorKey),
                NativeMessageKind.Error, Text);
            yield break;
        }
        var contexts = state.NumberContexts.IsDefault ? [] : state.NumberContexts;
        if (contexts.IsEmpty)
        {
            yield return style.Card("native.dashboard.numbers.empty",
            [
                style.Text("native.dashboard.numbers.empty.title", Text("NativeDashboard_NumbersEmptyTitle"),
                    TextRole.Title3, heading: true),
                style.Text("native.dashboard.numbers.empty.description",
                    Text("NativeDashboard_NumbersEmptyDescription"), TextRole.Body2, AppTextTone.Secondary),
            ], padding: LayoutMetrics.LargeCardInset);
            yield break;
        }
        yield return new VGrid("native.dashboard.numbers.grid")
        {
            Columns = style.ViewportWidth < LayoutMetrics.DesktopWidth ? 2 : 3,
            Spacing = LayoutMetrics.ItemGap,
            RowSpacing = LayoutMetrics.ItemGap,
            Children = [.. contexts.Select(context => NumberCard(style, context))],
        };
    }

    private static IEnumerable<Element> VocabularySummary(AppStyle style, VocabProgressSummary summary)
    {
        yield return new VGrid("native.dashboard.vocab.stats")
        {
            Columns = style.ViewportWidth < LayoutMetrics.DesktopWidth ? 2 : 4,
            Spacing = LayoutMetrics.ItemGap,
            RowSpacing = LayoutMetrics.ItemGap,
            Children =
            [
                VocabularyTile(style, summary.New, Text("Dashboard_VocabNew"), "new", AppTextTone.Primary),
                VocabularyTile(style, summary.Learning, Text("Dashboard_VocabLearning"), "learning"),
                VocabularyTile(style, summary.Review, Text("Dashboard_VocabReview"), "review"),
                VocabularyTile(style, summary.Known, Text("Dashboard_VocabKnown"), "known", AppTextTone.Success),
            ],
        };
        var total = summary.New + summary.Learning + summary.Review + summary.Known;
        if (total <= 0)
            yield break;
        // Source :156 WithAdaptiveStack(340): a column below 340 pt of row width or from the
        // xLarge text size, else a row. Waits for Next runtime: a per-view width (see the README
        // "Runtime gaps"); the row width comes from the window width and the source paddings.
        var rowWidth = style.ViewportWidth - 2 * LayoutMetrics.PageGutter(style.ViewportWidth)
            - 2 * LayoutMetrics.CardInset;
        var vertical = style.DynamicType >= XLargeDynamicType || rowWidth < 340;
        yield return style.Card("native.dashboard.vocab.summary",
        [
            new Surface("native.dashboard.vocab.summary.row")
            {
                Axis = vertical ? "vertical" : "horizontal",
                Alignment = vertical ? "leading" : "center",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    style.Text("native.dashboard.vocab.total",
                        $"{Text("Dashboard_TotalWordsLabel")} {total.ToString(CultureInfo.CurrentCulture)}",
                        TextRole.Body1),
                    style.Text("native.dashboard.vocab.accuracy",
                        $"{Text("Dashboard_WeeklyAccuracyLabel")} "
                        + $"{Math.Round(summary.SuccessRate7d * 100).ToString(CultureInfo.CurrentCulture)}%",
                        TextRole.Body2, AppTextTone.Secondary),
                ],
            },
        ]);
    }

    // Source VocabularyTile: the count over the label at leading, in a full-width card padded 16
    // (the old style.Card adds no padding of its own).
    private static Surface VocabularyTile(AppStyle style, int count, string label, string name,
        AppTextTone tone = AppTextTone.Body)
    {
        var id = $"native.dashboard.vocab.stat.{name}";
        return style.Card(id,
        [
            style.Text(id + ".value", count.ToString(CultureInfo.CurrentCulture), TextRole.StatNumber, tone),
            style.Text(id + ".label", label, TextRole.Small, AppTextTone.Secondary),
        ], spacing: LayoutMetrics.ItemGap);
    }

    private static Surface NumberCard(AppStyle style, NativeNumberContextStat context)
    {
        var id = $"native.dashboard.numbers.context.{Uri.EscapeDataString(context.ContextCode)}";
        var title = new List<Element>
        {
            AppStyle.Glyph(id + ".symbol", NumberContextSymbol(context.ContextCode), AppColors.Text,
                imageScale: AppStyle.SourceImageScale),
            // StyledText has no FlexibleWidth; a flexible leading Surface matches source
            // WithFlexibleWidth() without a Spacer taking half of the row.
            new Surface(id + ".title.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children = [style.Text(id + ".title", context.ContextCode, TextRole.Body2Strong)],
            },
        };
        if (context.DueCount > 0)
            title.Add(new Surface(id + ".due")
            {
                PaddingTop = 5,
                PaddingBottom = 5,
                PaddingLeading = 9,
                PaddingTrailing = 9,
                CornerRadius = style.Appearance.BootstrapRadius,
                FillLight = style.Appearance.Warning.Light,
                FillDark = style.Appearance.Warning.Dark,
                Children =
                [
                    style.Text(id + ".due.text", Format("NativeDashboard_NumbersDue", context.DueCount),
                        TextRole.BadgeSmall, color: new("#212529", "#212529")),
                ],
            });
        return style.Card(id,
        [
            new Surface(id + ".header")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Children = [.. title],
            },
            // Source DashboardLearningProgressView.cs:111-113: an 8 pt completion bar.
            AppStyle.Bar(id + ".progress", Math.Clamp(context.MasteryPercentage, 0, 100), 100, 8,
                completion: true, context.ContextCode),
            style.Text(id + ".correct", Format("NativeDashboard_NumbersCorrect", context.CorrectCount,
                context.TotalCount), TextRole.Small, AppTextTone.Secondary),
        ], spacing: LayoutMetrics.ItemGap);
    }
}
