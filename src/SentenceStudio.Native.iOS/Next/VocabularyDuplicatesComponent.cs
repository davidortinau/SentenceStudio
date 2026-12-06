using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Clean Up Duplicates (source Features/Vocabulary/VocabularyDuplicatesView) on the shared
/// <see cref="VocabularyBrowser"/>: Merge all for the safe groups, the AI report, the groups to
/// review (choose copies, Keep This, Edit, Merge, Keep Apart, Skip) and the ones that cannot merge.
/// </summary>
/// <remarks>
/// Source NativeForm.CenteredRow puts Merge all and Resolve with AI on the page, centered, with no
/// row background (<see cref="NextStyle.CenteredRow"/>). Each copy is named with its position for
/// VoiceOver, as in the source.
/// </remarks>
internal sealed class VocabularyDuplicatesComponent(NextApplicationController controller) : Component
{
    private const string Prefix = "native.vocabulary.duplicates";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var browser = controller.Vocabulary;
        if (browser?.DuplicatePanel is not { } panel)
            return new Form(Prefix)
            {
                TitleDisplayMode = "inline",
                BackgroundLight = NextRoles.Page,
                BackgroundDark = NextRoles.Page,
                RowBackgroundLight = NextRoles.Card,
                RowBackgroundDark = NextRoles.Card,
                Title = text("Vocabulary_DuplicatesCleanUp"),
                Children = [new Section(Prefix + ".loading")
                {
                    Children = [new Progress(Prefix + ".status") { Title = text("Common_Loading") }]
                }],
            };
        var sections = new List<Element> { Summary(panel, browser, text) };
        if (panel.DecisionList.Count > 0)
            sections.Add(Decisions(panel, browser, text));
        var review = panel.ReviewGroups;
        if (review.Count > 0)
        {
            sections.Add(new Section(Prefix + ".review")
            {
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
                Title = text("Vocabulary_DuplicatesNeedReview"),
                Children = [controller.Style.Text(Prefix + ".review.note",
                    text("Vocabulary_DuplicatesNeedReviewNote"), SourceTextRole.Small, NextTextTone.Secondary)],
            });
            sections.AddRange(review.Select(group => ReviewGroup(panel, group, browser, text)));
        }
        var blocked = panel.BlockedGroups;
        if (blocked.Count > 0)
            sections.Add(new Section(Prefix + ".cantmerge")
            {
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
                Title = text("Vocabulary_DuplicatesCantMerge"),
                Children = [.. blocked.SelectMany(group => BlockedRows(panel, group, browser, text))],
            });
        if (!panel.Running && panel.RemainingGroupCount > 0)
            sections.Add(new Section(Prefix + ".more.section")
            {
                Children = [new ActionButton(Prefix + ".more")
                {
                    Title = Format(text, "Vocabulary_DuplicatesShowMore", panel.RemainingGroupCount),
                    Style = "bordered",
                    Action = () => controller.RunVocabulary(browser.ShowMoreDuplicatesAsync),
                }],
            });
        return new Form(Prefix)
        {
            TitleDisplayMode = "inline",
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = browser.DuplicatesTitle,
            Children = [.. sections],
        };
    }

    private Section Summary(VocabularyDuplicatePanel panel, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.Style;
        var rows = new List<Element>();
        if (panel.Running)
            rows.Add(new Progress(Prefix + ".status") { Title = panel.Status });
        else
            rows.Add(style.Text(Prefix + ".status", panel.Status, SourceTextRole.Body1));
        if (!string.IsNullOrWhiteSpace(panel.FocusLabel))
            rows.Add(style.Text(Prefix + ".focus",
                VocabularyDuplicateFinder.FocusNote(panel.FocusLabel, text), SourceTextRole.Small,
                NextTextTone.Secondary));
        if (panel.CanMergeAll)
        {
            rows.Add(style.Text(Prefix + ".summary",
                Format(text, "Vocabulary_DuplicatesSafeSummary", panel.MergeAllCopyCount), SourceTextRole.Body1));
            rows.Add(NextStyle.CenteredRow(Prefix + ".mergeall.row", NextStyle.Prominent(Prefix + ".mergeall",
                Format(text, "Vocabulary_DuplicatesMergeAll", panel.MergeAllCopyCount), true,
                () => controller.RunVocabulary(browser.MergeAllDuplicatesAsync))));
        }
        else if (!panel.Running && panel.Groups.Count > 0)
            rows.Add(style.Text(Prefix + ".summary", text("Vocabulary_DuplicatesNothingSafe"),
                SourceTextRole.Body1));
        // Resolve with AI: prominent unless Merge all already is.
        if (panel.CanResolveWithAi)
        {
            Action resolve = () => controller.RunVocabulary(browser.ResolveDuplicatesWithAiAsync);
            rows.Add(NextStyle.CenteredRow(Prefix + ".resolveai.row", panel.CanMergeAll
                ? new ActionButton(Prefix + ".resolveai")
                {
                    Title = text("Vocabulary_DuplicatesResolveWithAi"),
                    Style = "bordered",
                    Action = resolve,
                }
                : NextStyle.Prominent(Prefix + ".resolveai", text("Vocabulary_DuplicatesResolveWithAi"), true, resolve)));
        }
        if (!panel.Running)
            for (var index = 0; index < panel.Results.Count; index++)
                rows.Add(style.Text($"{Prefix}.result.{index}", panel.Results[index], SourceTextRole.Body1));
        return new Section(Prefix + ".summary.section") { Children = [.. rows] };
    }

    private Section Decisions(VocabularyDuplicatePanel panel, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.Style;
        var rows = new List<Element>();
        foreach (var decision in panel.DecisionList)
        {
            var id = $"{Prefix}.decision.{Uri.EscapeDataString(decision.Id)}";
            var lines = new List<Element>
            {
                style.Text(id + ".text", VocabularyDuplicateFinder.DecisionText(decision, text), SourceTextRole.Body1),
            };
            if (!string.IsNullOrWhiteSpace(decision.Reason))
                lines.Add(style.Text(id + ".reason", decision.Reason, SourceTextRole.Small, NextTextTone.Secondary));
            var decided = decision.Id;
            rows.Add(new HStack(id)
            {
                Children =
                [
                    new VStack(id + ".lines") { Children = [.. lines] },
                    new Spacer(id + ".spacer"),
                    new ActionButton(id + ".undo")
                    {
                        Title = text("Vocabulary_DuplicatesUndo"),
                        Symbol = "arrow.uturn.backward",
                        Style = "bordered",
                        IsEnabled = !panel.Running,
                        AccessibilityText = $"{text("Vocabulary_DuplicatesUndo")}, {decision.DisplayTerm}",
                        Action = () => controller.RunVocabulary(() => browser.UndoDuplicateDecisionAsync(decided)),
                    },
                ],
            });
        }
        return new Section(Prefix + ".decisions")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Vocabulary_DuplicatesAiReport"),
            Children = [.. rows],
        };
    }

    private Section ReviewGroup(VocabularyDuplicatePanel panel, NativeVocabularyDuplicateGroup group,
        NextVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.Style;
        var id = GroupId(group);
        var rows = new List<Element>
        {
            new HStack(id + ".warning")
            {
                Children =
                [
                    NextStyle.Glyph(id + ".warning.icon", "exclamationmark.triangle.fill", NextRoles.Warning, imageScale: NextStyle.SourceImageScale),
                    style.Text(id + ".differences",
                        string.Join(", ", VocabularyDuplicateFinder.Differences(group, text)),
                        SourceTextRole.Body2, strong: true),
                ],
            },
        };
        if (panel.SuggestionFor(group) is { } suggestion)
            rows.Add(Marker("sparkles", VocabularyDuplicateFinder.AiSuggestionText(suggestion, text),
                NextTextTone.Secondary, id + ".suggestion"));
        var choice = VocabularyDuplicatePanel.OffersChoice(group);
        if (choice)
            rows.Add(style.Text(id + ".hint", text("Vocabulary_DuplicatesChooseHint"), SourceTextRole.Small,
                NextTextTone.Secondary));
        var keeper = panel.KeeperOf(group);
        var copies = VocabularyDuplicateFinder.KeeperFirst(group, keeper).ToList();
        for (var index = 0; index < copies.Count; index++)
        {
            var word = copies[index];
            var position = Format(text, "Vocabulary_DuplicatesCopyPosition", index + 1, copies.Count);
            var wordId = $"{Prefix}.word.{word.Id}";
            var copy = CopyRows(panel, group, word, keeper, text);
            if (choice)
            {
                var included = panel.IsIncluded(word);
                var spoken = new List<string> { word.NativeTerm, position,
                    VocabularyDuplicateFinder.CopyDetails(group, word, text).Replace('\n', ' ') };
                if (word.Id == keeper)
                    spoken.Add(text("Vocabulary_DuplicatesKeep"));
                rows.Add(new Button(wordId + ".choose")
                {
                    AccessibilityText = string.Join(", ", spoken),
                    AccessibilitySelected = included,
                    Action = () => browser.ToggleDuplicateCopy(group.NormalizedTerm, word.Id),
                    Children = [new HStack(wordId + ".choose.row")
                    {
                        Children =
                        [
                            NextStyle.Glyph(wordId + ".choose.mark", included ? "checkmark.circle.fill" : "circle",
                                included ? NextRoles.Primary : NextRoles.Secondary, size: 22),
                            new VStack(wordId) { Children = [.. copy] },
                        ],
                    }],
                });
            }
            else
                rows.Add(new VStack(wordId) { Children = [.. copy] });
            var buttons = new List<Element>
            {
                new ActionButton(wordId + ".edit")
                {
                    Title = text("Vocabulary_DuplicatesEdit"),
                    Symbol = "pencil",
                    Style = "bordered",
                    IsEnabled = !panel.Running,
                    AccessibilityText = $"{text("Vocabulary_DuplicatesEdit")}, {word.NativeTerm}, {position}",
                    Action = () => browser.EditDuplicateCopy(word.Id),
                },
            };
            if (word.Id != keeper && !word.UsedByOthers)
                buttons.Add(new ActionButton(wordId + ".makekeeper")
                {
                    Title = text("Vocabulary_DuplicatesKeepThis"),
                    Symbol = "checkmark.circle",
                    Style = "bordered",
                    IsEnabled = !panel.Running,
                    AccessibilityText = $"{text("Vocabulary_DuplicatesKeepThis")}, {word.NativeTerm}, {position}",
                    Action = () => browser.ChooseDuplicateKeeper(group.NormalizedTerm, word.Id),
                });
            rows.Add(new HStack(wordId + ".actions") { Children = [new Spacer(wordId + ".actions.spacer"), .. buttons] });
        }
        rows.Add(new HStack(id + ".buttons")
        {
            Children =
            [
                new ActionButton(id + ".merge")
                {
                    Title = text("Vocabulary_DuplicatesMerge"),
                    Style = "bordered",
                    IsEnabled = !panel.Running && panel.Chosen(group).Count >= 2,
                    Action = () => controller.RunVocabulary(() => browser.MergeDuplicatesAsync(group.NormalizedTerm)),
                },
                new ActionButton(id + ".keepapart")
                {
                    Title = text("Vocabulary_DuplicatesKeepApart"),
                    Style = "bordered",
                    IsEnabled = VocabularyDuplicatePanel.CanKeepApart(panel, group),
                    Action = () => controller.RunVocabulary(() => browser.KeepDuplicatesApartAsync(group.NormalizedTerm)),
                },
                new ActionButton(id + ".skip")
                {
                    Title = text("Vocabulary_DuplicatesSkip"),
                    Style = "bordered",
                    IsEnabled = !panel.Running,
                    Action = () => browser.SkipDuplicates(group.NormalizedTerm),
                },
            ],
        });
        return new Section(id)
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = group.DisplayTerm,
            Children = [.. rows],
        };
    }

    private List<Element> CopyRows(VocabularyDuplicatePanel panel, NativeVocabularyDuplicateGroup group,
        NativeVocabularyDuplicateWord word, string keeperId, Func<string, string> text)
    {
        var style = controller.Style;
        var id = $"{Prefix}.word.{word.Id}";
        var isKeeper = word.Id == keeperId;
        var rows = new List<Element>
        {
            style.Text(id + ".native", word.NativeTerm, SourceTextRole.Body1, strong: isKeeper),
            style.Text(id + ".details", VocabularyDuplicateFinder.CopyDetails(group, word, text),
                SourceTextRole.Small, NextTextTone.Secondary),
        };
        if (isKeeper)
            rows.Add(Marker("checkmark.circle.fill", text("Vocabulary_DuplicatesKeep"), NextTextTone.Success,
                id + ".keeper"));
        if (word.Id == panel.FocusedWordId)
            rows.Add(Marker("scope", text("Vocabulary_DuplicatesCurrentWord"), NextTextTone.Primary,
                id + ".current"));
        return rows;
    }

    private IEnumerable<Element> BlockedRows(VocabularyDuplicatePanel panel, NativeVocabularyDuplicateGroup group,
        NextVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.Style;
        var id = GroupId(group);
        yield return style.Text(id + ".term",
            $"{group.DisplayTerm} ({Format(text, "Vocabulary_DuplicatesCopies", group.Words.Count)})",
            SourceTextRole.Body1, strong: true);
        yield return style.Text(id + ".reason", VocabularyDuplicateFinder.BlockedReason(group, text),
            SourceTextRole.Small, NextTextTone.Secondary);
        if (!string.IsNullOrWhiteSpace(group.RecommendedKeeperId))
            yield return new ActionButton(id + ".merge")
            {
                Title = text("Vocabulary_DuplicatesMerge"),
                Style = "bordered",
                IsEnabled = !panel.Running,
                Action = () => controller.RunVocabulary(() => browser.MergeDuplicatesAsync(group.NormalizedTerm)),
            };
    }

    private HStack Marker(string symbol, string label, NextTextTone tone, string id) =>
        new(id + ".marker")
        {
            Children =
            [
                NextStyle.Glyph(id + ".icon", symbol, NextStyle.RoleOf(tone), imageScale: NextStyle.SourceImageScale),
                controller.Style.Text(id, label, SourceTextRole.Small, tone),
            ],
        };

    private static string GroupId(NativeVocabularyDuplicateGroup group) =>
        $"{Prefix}.group.{Uri.EscapeDataString(group.NormalizedTerm)}";

    private static string Format(Func<string, string> text, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, text(key), values);
}
