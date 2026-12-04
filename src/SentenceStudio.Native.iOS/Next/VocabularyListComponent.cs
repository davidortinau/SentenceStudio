using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Common;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Vocabulary list (source Features/Vocabulary/VocabularyListView, phone layout) on the
/// shared <see cref="VocabularyBrowser"/>.
/// </summary>
/// <remarks>
/// Waits for Next runtime: Searchable (the system search field with filter tokens), R11 Menu
/// (the toolbar filter menu and the select-mode actions menu), SwipeRow (row Delete and Study),
/// R13 confirmationDialog, a navigation subtitle, and accessibility selected/label. Until then
/// the search is a TextField, sort and filters are an in-page section, the select actions are
/// in a section, the row actions show under the row's ellipsis, and every confirmation is one
/// sheet over the page.
/// </remarks>
internal sealed class VocabularyListComponent(NextApplicationController controller) : Component
{
    private const string Prefix = "native.vocabulary";
    private const string DialogId = "native.vocabulary.dialog";

    /// <summary>Source VocabularyListView.InlineValueLimit: a longer filter opens the chooser.</summary>
    internal const int InlineValueLimit = 30;

    /// <summary>Source VocabularyListView.ChooserRowLimit: the chooser's search finds the rest.</summary>
    internal const int ChooserRowLimit = 100;

    private string? _expandedId;

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var browser = controller.Vocabulary;
        if (browser is null)
            return new Sheet(DialogId)
            {
                Children = [new Toolbar(Prefix + ".toolbar")
                {
                    Children = [new Form(Prefix + ".screen") { BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Title = text("Vocabulary_Title") }]
                }],
            };
        var state = browser.ListState;
        var ready = !state.Loading && !state.Blocked && state.ErrorKey is null;
        var sections = new List<Element>();

        // Waits for Next runtime: navigation subtitle (source WithNavigationSubtitle shows the count).
        var subtitle = browser.ListSubtitle(state);
        if (subtitle.Length > 0)
            sections.Add(new Section(Prefix + ".subtitle.section")
            {
                Children = [new Caption(Prefix + ".subtitle") { Value = subtitle }]
            });

        // Waits for Next runtime: Searchable (source BrowserPage.PageSearch with filter tokens).
        // No search while the owner is unknown, as the source does.
        if (!state.Blocked)
        {
            var search = new List<Element>
            {
                new TextField(Prefix + ".search")
                {
                    Placeholder = text("Vocabulary_SearchPlaceholder"),
                    Value = state.Filters.FieldText,
                    Changed = browser.SearchField,
                },
            };
            if (state.Filters.HasActiveFilters)
                search.Add(new ActionButton(Prefix + ".search.clear")
                {
                    Title = text("Vocabulary_ClearFilters"),
                    Symbol = "xmark",
                    Action = browser.ClearFilters,
                });
            sections.Add(new Section(Prefix + ".search.section") { Children = [.. search] });
        }

        if (state.Selecting)
            sections.Add(SelectActions(state, browser, text));
        else if (ready)
            sections.Add(FilterSection(state, browser, text));

        sections.Add(new Section(Prefix + ".list") { Children = [.. Results(state, browser, text)] });

        var page = new Form(Prefix + ".screen")
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = text("Vocabulary_Title"),
            Children = [.. sections],
        };
        var toolbar = new List<Element> { page };
        toolbar.AddRange(ToolbarActions(state, browser, ready, text).Select((action, index) =>
            new ToolbarItem($"{Prefix}.toolbar.action.{index}")
            {
                Placement = "primaryAction", Children = [action]
            }));
        return Dialog(browser, state, text,
            new Toolbar(Prefix + ".toolbar") { Children = [.. toolbar] });
    }

    // ------------------------------------------------------------------ toolbar

    private IEnumerable<Element> ToolbarActions(VocabularyBrowserList state,
        NextVocabularyBrowser browser, bool ready, Func<string, string> text)
    {
        if (state.Selecting)
        {
            yield return new ActionButton(Prefix + ".select.all")
            {
                Title = text("Vocabulary_SelectAll"),
                Action = browser.SelectAllFiltered,
            };
            yield return new ActionButton(Prefix + ".select.done")
            {
                Title = text("Common_Done"),
                Action = () => browser.SetSelecting(false),
            };
            yield break;
        }
        // Waits for Next runtime: Recent lookups on Next (source toolbar clock.arrow.circlepath
        // opens Lookups, which is not ported to Next yet).
        yield return new ActionButton(Prefix + ".duplicates.open")
        {
            Title = text("Vocabulary_DuplicatesCleanUp"),
            Symbol = "square.on.square",
            Action = controller.OpenVocabularyDuplicates,
        };
        yield return new ActionButton(Prefix + ".add")
        {
            Title = text("Vocabulary_Add"),
            Symbol = "plus",
            IsEnabled = ready,
            Action = controller.AddVocabularyWord,
        };
        yield return new ActionButton(Prefix + ".select")
        {
            Title = text("NativeVocabulary_Select"),
            Symbol = "checklist",
            IsEnabled = ready,
            Action = () => browser.SetSelecting(true),
        };
    }

    /// <summary>
    /// Stands in for the source filter menu (R11 Menu): Sort, one picker per filter (a chooser
    /// button for a long one), and Clear All Filters.
    /// </summary>
    private Section FilterSection(VocabularyBrowserList state, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        // Waits for Next runtime: R11 Menu (source BrowserPage.FilterMenu "native.vocabulary.filters.open").
        var children = new List<Element>
        {
            new HStack(Prefix + ".sort")
            {
                Children =
                [
                    SortButton("added", "Vocabulary_SortAdded", state, browser, text),
                    SortButton("updated", "Vocabulary_SortUpdated", state, browser, text),
                ],
            },
        };
        foreach (var filter in FilterChoices(state, text))
        {
            var current = state.Filters.FilterValue(filter.Type, false);
            if (filter.Values.Count > InlineValueLimit)
            {
                children.Add(new ActionButton($"{Prefix}.filter.{filter.Type}.choose")
                {
                    Title = $"{text(filter.LabelKey)}: {ChoiceTitle(filter, current, text)}",
                    Symbol = "chevron.up.chevron.down",
                    Action = () => browser.OpenChooser(filter),
                });
                continue;
            }
            var values = filter.Values;
            var known = values.Count;
            if (!string.IsNullOrWhiteSpace(current)
                && !values.Any(value => value.Equals(current, StringComparison.OrdinalIgnoreCase)))
                values = [.. values, current];
            var options = new List<PickerOption> { new() { Value = string.Empty, Title = text(filter.AllKey) } };
            options.AddRange(values.Select((value, index) => new PickerOption
            {
                Value = value,
                Title = index < known ? filter.ValueLabel?.Invoke(value) ?? value : value,
            }));
            var selected = values.FirstOrDefault(value =>
                value.Equals(current, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
            children.Add(new Picker($"{Prefix}.filter.{filter.Type}")
            {
                Title = text(filter.LabelKey),
                Style = "menu",
                Options = [.. options],
                Selection = selected,
                Changed = value => browser.ChangeWideFilter(filter.Type,
                    string.IsNullOrEmpty(value) ? null : value),
            });
        }
        children.Add(new ActionButton(Prefix + ".filters.clear")
        {
            Title = text("Vocabulary_ClearFilters"),
            IsEnabled = state.Filters.HasActiveFilters,
            Action = browser.ClearFilters,
        });
        return new Section(Prefix + ".filters")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Vocabulary_Filters"),
            Children = [.. children],
        };
    }

    private static ActionButton SortButton(string sort, string labelKey,
        VocabularyBrowserList state, NextVocabularyBrowser browser, Func<string, string> text) =>
        new($"{Prefix}.sort.{sort}")
        {
            Title = state.SortField == sort
                ? $"{text(labelKey)} {(state.SortDescending ? "↓" : "↑")}" : text(labelKey),
            Style = state.SortField == sort ? "borderedProminent" : "bordered",
            Action = () => browser.SetSort(sort),
        };

    /// <summary>
    /// Stands in for the select-mode actions menu (R11 Menu): Set Status, Set Language, Add
    /// Tags and Delete for the chosen words.
    /// </summary>
    private Section SelectActions(VocabularyBrowserList state, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        // Waits for Next runtime: R11 Menu (source "native.vocabulary.select.actions").
        var children = new List<Element>();
        void Add(VocabularyLearnerAction action, string id, string symbol) =>
            children.Add(new ActionButton($"{Prefix}.select.{id}")
            {
                Title = text(VocabularyBrowser.ActionKey(action)),
                Symbol = symbol,
                Action = () => controller.RunVocabulary(() => browser.RequestMarkSelectedAsync(action)),
            });
        if (state.OffersMarkKnown)
            Add(VocabularyLearnerAction.MarkKnown, "mark-known", "checkmark.circle");
        Add(VocabularyLearnerAction.PracticeAgain, "practice-again", "arrow.counterclockwise");
        Add(VocabularyLearnerAction.StartOver, "start-over", "arrow.uturn.backward");
        var languages = Constants.Languages;
        children.Add(new Picker(Prefix + ".select.language")
        {
            Title = text("Vocabulary_BulkActionSetLanguage"),
            Style = "menu",
            Options =
            [
                new PickerOption { Value = string.Empty, Title = text("Vocabulary_BulkSetLanguagePlaceholder") },
                .. languages.Select(language => new PickerOption { Value = language, Title = language }),
            ],
            // The first option stands for "no change": the chosen words may hold several.
            Selection = string.Empty,
            Changed = value =>
            {
                if (!string.IsNullOrEmpty(value))
                    controller.RunVocabulary(() => browser.SetSelectedLanguageAsync(value));
            },
        });
        children.Add(new ActionButton(Prefix + ".select.tags")
        {
            Title = text("Vocabulary_BulkActionAddTags"),
            Symbol = "tag",
            Action = browser.OpenTagEntry,
        });
        children.Add(new ActionButton(Prefix + ".select.delete")
        {
            Title = text("Vocabulary_BulkActionDelete"),
            Symbol = "trash",
            TintLight = controller.Appearance.DangerButtonFill.Light,
            TintDark = controller.Appearance.DangerButtonFill.Dark,
            Action = browser.RequestBulkDelete,
        });
        return new Section(Prefix + ".select.actions")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("NativeVocabulary_BulkActions"),
            Children = [.. children],
        };
    }

    // ------------------------------------------------------------------ results

    private IEnumerable<Element> Results(VocabularyBrowserList state, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.Style;
        if (state.Loading)
        {
            yield return new Progress(Prefix + ".status") { Title = text("Common_Loading") };
            yield break;
        }
        if (state.Blocked || state.ErrorKey is not null)
        {
            yield return style.Text(Prefix + ".status", text(state.ErrorKey ?? "Vocabulary_NoActiveProfile"),
                SourceTextRole.Body1, NextTextTone.Danger);
            if (!state.Blocked)
                yield return new ActionButton(Prefix + ".retry")
                {
                    Title = text("Common_Retry"),
                    Symbol = "arrow.clockwise",
                    Action = browser.Reload,
                };
            yield break;
        }
        if (!string.IsNullOrWhiteSpace(state.Feedback))
            yield return style.Text(Prefix + ".feedback", state.Feedback, SourceTextRole.Body2,
                state.FeedbackWarning ? NextTextTone.Danger : NextTextTone.Body);
        if (state.FilteredWords.Count == 0)
        {
            yield return style.Text(Prefix + ".status", text(state.Catalog.Words.Count == 0
                    ? "Vocabulary_NoWordsYet" : "Vocabulary_NoMatchFilter"),
                SourceTextRole.Body1, NextTextTone.Secondary);
            if (state.Catalog.Words.Count == 0)
                yield return new ActionButton(Prefix + ".empty.add")
                {
                    Title = text("Vocabulary_AddFirstWord"),
                    Style = "borderedProminent",
                    Action = controller.AddVocabularyWord,
                };
            yield break;
        }
        foreach (var word in state.ShownWords)
        {
            if (state.Selecting)
                yield return SelectRow(word, state.Selected.Contains(word.Id), browser, text);
            else
                foreach (var element in ListRow(word, browser, text))
                    yield return element;
        }
        if (state.HiddenWordCount > 0)
            yield return new ActionButton(Prefix + ".loadMore")
            {
                Title = text("Common_LoadMore"),
                Action = browser.ShowMoreRows,
            };
    }

    private IEnumerable<Element> ListRow(NativeVocabularyEntry word, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.Style;
        var id = $"{Prefix}.card.{word.Id}";
        var status = text(StatusKey(word));
        // Waits for Next runtime: accessibility label (source "{target}, {native}, {status}").
        yield return new HStack(id + ".row")
        {
            Children =
            [
                new Button(id)
                {
                    Action = () => controller.OpenVocabularyWord(word.Id),
                    Children = [new HStack(id + ".label")
                    {
                        Children =
                        [
                            NextStyle.Glyph(id + ".icon", word.LexicalUnitType switch
                            {
                                LexicalUnitType.Phrase => "text.quote",
                                LexicalUnitType.Sentence => "text.alignleft",
                                _ => "textformat"
                            }),
                            new VStack(id + ".terms")
                            {
                                Children =
                                [
                                    style.Text(id + ".target", word.TargetTerm, SourceTextRole.ListTitle),
                                    style.Text(id + ".native", word.NativeTerm, SourceTextRole.Body2,
                                        NextTextTone.Secondary),
                                    style.Text(id + ".details", Details(word, text), SourceTextRole.Small,
                                        NextTextTone.Secondary),
                                ],
                            },
                            new Spacer(id + ".spacer"),
                            style.Text(id + ".status", status, SourceTextRole.Small,
                                word.IsKnown ? NextTextTone.Success : NextTextTone.Secondary),
                        ],
                    }],
                },
                // Waits for Next runtime: SwipeRow (source Views.SwipeRow "{id}.swipe"). This
                // button shows the row's swipe actions under it.
                new Button(id + ".swipe")
                {
                    Action = () =>
                    {
                        _expandedId = _expandedId == word.Id ? null : word.Id;
                        Render("vocabulary-row-actions");
                    },
                    Children = [new Symbol(id + ".swipe.icon") { Name = "ellipsis.circle" }],
                },
            ],
        };
        if (_expandedId != word.Id)
            yield break;
        // Red, not destructive: it asks first (source).
        yield return new ActionButton(id + ".delete")
        {
            Title = text("Common_Delete"),
            Symbol = "trash",
            TintLight = controller.Appearance.DangerButtonFill.Light,
            TintDark = controller.Appearance.DangerButtonFill.Dark,
            Action = () => browser.RequestListDelete(word.Id),
        };
        // Waits for Next runtime: Choose My Own on Next (source swipe Study "{id}.study" opens
        // Choose My Own with the word's resources; Next has no Choose My Own yet).
    }

    private Element SelectRow(NativeVocabularyEntry word, bool selected, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.Style;
        var id = $"{Prefix}.select.{word.Id}";
        // Waits for Next runtime: accessibility selected (source WithAccessibilitySelected).
        return new Button(id)
        {
            Action = () => browser.ToggleSelected(word.Id),
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    new Symbol(id + ".mark") { Name = selected ? "checkmark.circle.fill" : "circle" },
                    new VStack(id + ".terms")
                    {
                        Children =
                        [
                            style.Text(id + ".target", word.TargetTerm, SourceTextRole.ListTitle),
                            style.Text(id + ".native", word.NativeTerm, SourceTextRole.Body2,
                                NextTextTone.Secondary),
                        ],
                    },
                    new Spacer(id + ".spacer"),
                    style.Text(id + ".status", text(StatusKey(word)), SourceTextRole.Small,
                        word.IsKnown ? NextTextTone.Success : NextTextTone.Secondary),
                ],
            }],
        };
    }

    // ------------------------------------------------------------------ dialogs

    /// <summary>
    /// Stands in for the source confirmation dialogs (R13) and the Add Tags and filter chooser
    /// sheets: one sheet over the page, its content chosen by what waits. A swipe down cancels.
    /// </summary>
    private Sheet Dialog(NextVocabularyBrowser browser, VocabularyBrowserList state,
        Func<string, string> text, Element page)
    {
        Element? destination = null;
        var detents = "height:220";
        Action dismissed = () => { };
        if (browser.ListDeleteMessage is { } deleteMessage)
        {
            destination = Confirm(DialogId + ".delete", deleteMessage, Prefix + ".delete",
                text("Common_Delete"), () => controller.RunVocabulary(browser.ConfirmListDeleteAsync),
                browser.CancelListDelete);
            dismissed = browser.CancelListDeleteLater;
        }
        else if (browser.StartOverSelectedMessage is { } startOver)
        {
            destination = Confirm(DialogId + ".start-over", startOver, Prefix + ".select.start-over",
                text("Vocabulary_StartOver"),
                () => controller.RunVocabulary(browser.ConfirmStartOverSelectedAsync),
                browser.CancelStartOverSelected);
            dismissed = browser.CancelStartOverLater;
        }
        else if (browser.BulkDeleteMessage is { } bulkDelete)
        {
            destination = Confirm(DialogId + ".bulk-delete", bulkDelete, Prefix + ".select.delete",
                text("Common_Delete"), () => controller.RunVocabulary(browser.ConfirmBulkDeleteAsync),
                browser.CancelBulkDelete);
            dismissed = browser.CancelBulkDeleteLater;
        }
        else if (browser.IsTagEntryOpen)
        {
            destination = TagEntry(browser, text);
            detents = "medium";
            dismissed = browser.CancelTagEntryLater;
        }
        else if (browser.Chooser is { } chooser)
        {
            destination = Chooser(chooser, browser, text);
            detents = "medium,large";
            dismissed = browser.CancelChooser;
        }
        return new Sheet(DialogId)
        {
            Destination = destination,
            Detents = detents,
            DragIndicator = "visible",
            Dismissed = _ => dismissed(),
            Children = [page],
        };
    }

    private VStack Confirm(string id, string message, string actionId, string confirmTitle,
        Action confirm, Action cancel) =>
        new(id)
        {
            Children =
            [
                new Text(id + ".message") { Value = message },
                new ActionButton(actionId + ".confirm")
                {
                    Title = confirmTitle,
                    Role = "destructive",
                    Style = "borderedProminent",
                    TintLight = controller.Appearance.DangerButtonFill.Light,
                    TintDark = controller.Appearance.DangerButtonFill.Dark,
                    FullWidth = true,
                    Action = confirm,
                },
                new ActionButton(actionId + ".cancel")
                {
                    Title = NextApplicationController.Text("Common_Cancel"),
                    Role = "cancel",
                    Style = "bordered",
                    FullWidth = true,
                    Action = cancel,
                },
            ],
        };

    /// <summary>Source bulkTagsInput: the one field, Cancel and Add (off until a tag is typed).</summary>
    private static Element TagEntry(NextVocabularyBrowser browser, Func<string, string> text) =>
        new NavigationStack(Prefix + ".select.tags.sheet")
        {
            Children = [new Toolbar(Prefix + ".select.tags.toolbar")
            {
                Children =
                [
                    new Form(Prefix + ".select.tags.screen")
                    {
                        BackgroundLight = NextRoles.Page,
                        BackgroundDark = NextRoles.Page,
                        RowBackgroundLight = NextRoles.Card,
                        RowBackgroundDark = NextRoles.Card,
                        Title = text("Vocabulary_BulkActionAddTags"),
                        Children = [new Section(Prefix + ".select.tags.form")
                        {
                            Children = [new TextField(Prefix + ".select.tags.field")
                            {
                                Placeholder = text("Vocabulary_BulkAddTagsPlaceholder"),
                                Value = browser.TagDraft,
                                Changed = browser.SetTagDraft,
                            }],
                        }],
                    },
                    new ToolbarItem(Prefix + ".select.tags.cancel.item")
                    {
                        Placement = "cancellationAction",
                        Children = [new ActionButton(Prefix + ".select.tags.cancel")
                        {
                            Title = text("Common_Cancel"),
                            Action = browser.CancelTagEntry,
                        }],
                    },
                    new ToolbarItem(Prefix + ".select.tags.add.item")
                    {
                        Placement = "confirmationAction",
                        Children = [new ActionButton(Prefix + ".select.tags.add")
                        {
                            Title = text("Common_Add"),
                            IsEnabled = browser.CanAddTags,
                            Action = () => browser.Run(browser.AddTagsToSelectedAsync),
                        }],
                    },
                ],
            }],
        };

    /// <summary>
    /// Source VocabularyListView.Chooser: the filter's title, Cancel, a search, and All and the
    /// matching values (the first <see cref="ChooserRowLimit"/>), the current one checked.
    /// </summary>
    private static Element Chooser(VocabularyFilterChoice filter, NextVocabularyBrowser browser,
        Func<string, string> text)
    {
        var current = browser.ChooserCurrent;
        var needle = browser.ChooserQuery.Trim();
        var rows = new List<Element>
        {
            ChooserRow(text(filter.AllKey), null, string.IsNullOrWhiteSpace(current), "all", browser)
        };
        var matches = filter.Values.Where(value => needle.Length == 0
                || value.Contains(needle, StringComparison.CurrentCultureIgnoreCase)
                || filter.ValueLabel?.Invoke(value).Contains(needle,
                    StringComparison.CurrentCultureIgnoreCase) == true)
            .ToList();
        var shown = matches.Take(ChooserRowLimit).ToList();
        if (!string.IsNullOrWhiteSpace(current) && needle.Length == 0
            && !shown.Any(value => value.Equals(current, StringComparison.OrdinalIgnoreCase)))
            rows.Add(ChooserRow(filter.ValueLabel?.Invoke(current) ?? current, current, true,
                $"value.{current}", browser));
        foreach (var value in shown)
            rows.Add(ChooserRow(filter.ValueLabel?.Invoke(value) ?? value, value,
                value.Equals(current, StringComparison.OrdinalIgnoreCase), $"value.{value}", browser));
        if (matches.Count > ChooserRowLimit)
            rows.Add(new Caption(Prefix + ".chooser.more")
            {
                Value = string.Format(CultureInfo.CurrentCulture, text("Vocabulary_ChooserMore"),
                    matches.Count - ChooserRowLimit)
            });
        // Waits for Next runtime: Searchable (source Views.Searchable "native.vocabulary.chooser.search").
        return new NavigationStack(Prefix + ".chooser")
        {
            Children = [new Toolbar(Prefix + ".chooser.toolbar")
            {
                Children =
                [
                    new Form(Prefix + ".chooser.screen")
                    {
                        BackgroundLight = NextRoles.Page,
                        BackgroundDark = NextRoles.Page,
                        RowBackgroundLight = NextRoles.Card,
                        RowBackgroundDark = NextRoles.Card,
                        Title = text(filter.LabelKey),
                        Children =
                        [
                            new Section(Prefix + ".chooser.search.section")
                            {
                                Children = [new TextField(Prefix + ".chooser.search")
                                {
                                    Placeholder = text("Common_Search"),
                                    Value = browser.ChooserQuery,
                                    Changed = browser.SearchChooser,
                                }],
                            },
                            new Section(Prefix + ".chooser.list") { Children = [.. rows] },
                        ],
                    },
                    new ToolbarItem(Prefix + ".chooser.cancel.item")
                    {
                        Placement = "cancellationAction",
                        Children = [new ActionButton(Prefix + ".chooser.cancel")
                        {
                            Title = text("Common_Cancel"),
                            Action = browser.CancelChooser,
                        }],
                    },
                ],
            }],
        };
    }

    private static Element ChooserRow(string title, string? value, bool selected, string id,
        NextVocabularyBrowser browser)
    {
        var key = $"{Prefix}.chooser.option.{id}";
        var label = new List<Element> { new Text(key + ".title") { Value = title }, new Spacer(key + ".spacer") };
        if (selected)
            label.Add(new Symbol(key + ".check") { Name = "checkmark" });
        return new Button(key)
        {
            Action = () => browser.ChooseValue(value),
            Children = [new HStack(key + ".label") { Children = [.. label] }],
        };
    }

    // ------------------------------------------------------------------ text

    private static string ChoiceTitle(VocabularyFilterChoice filter, string current,
        Func<string, string> text) =>
        string.IsNullOrWhiteSpace(current) ? text(filter.AllKey)
            : filter.ValueLabel?.Invoke(current) ?? current;

    /// <summary>Source VocabularyListView.FilterChoices.</summary>
    private static List<VocabularyFilterChoice> FilterChoices(
        VocabularyBrowserList state, Func<string, string> text)
    {
        var words = state.Catalog.Words;
        var resources = state.Catalog.Resources;
        var tags = words
            .Where(word => !string.IsNullOrWhiteSpace(word.Tags))
            .SelectMany(word => word.Tags!.Split(',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var lemmas = words.Select(word => word.Lemma)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var languages = words
            .Select(word => word.Language ?? word.AssociatedResources
                .FirstOrDefault(resource =>
                    !string.IsNullOrWhiteSpace(resource.Language))?.Language)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var choices = new List<VocabularyFilterChoice> {
            new("association", "Vocabulary_Association", "Vocabulary_AllWords",
                ["associated", "orphaned"],
                value => text(value == "associated"
                    ? "Vocabulary_Associated" : "Vocabulary_Orphaned")),
            new("type", "NativeResources_TypeFilter", "Vocabulary_FilterTypeAll",
                ["word", "phrase", "sentence"], value => text(value switch {
                    "word" => "Vocabulary_FilterTypeWord",
                    "phrase" => "Vocabulary_FilterTypePhrase",
                    _ => "Vocabulary_FilterTypeSentence"
                })),
            new("status", "Vocabulary_StatusLabel", "Vocabulary_AllStatus",
                ["known", "learning", "unknown"], value => text(value switch {
                    "known" => "Vocabulary_Known",
                    "learning" => "Vocabulary_Learning",
                    _ => "Vocabulary_Unknown"
                }))
        };
        if (resources.Count > 0)
            choices.Add(new("resource", "Vocabulary_ResourceLabel", "Vocabulary_AllResources",
                resources.Select(resource => resource.Title)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()));
        if (tags.Length > 0)
            choices.Add(new("tag", "Vocabulary_TagLabel", "Vocabulary_AllTags", tags));
        if (lemmas.Length > 0)
            choices.Add(new("lemma", "Vocabulary_LemmaLabel", "Vocabulary_AllLemmas", lemmas));
        if (languages.Length > 0)
            choices.Add(new("language", "Vocabulary_LanguageLabel", "Vocabulary_AllLanguages",
                languages));
        choices.Add(new("encoding", "Vocabulary_EncodingStrength", "Vocabulary_AllEncoding",
            ["strong", "good", "basic"], value => text(value switch {
                "strong" => "Vocabulary_Strong",
                "good" => "Vocabulary_Good",
                _ => "Vocabulary_Basic"
            })));
        return choices;
    }

    /// <summary>Source VocabularyListView.Details: encoding, language, resources (or orphaned), lemma and up to three tags.</summary>
    private static string Details(NativeVocabularyEntry word, Func<string, string> text)
    {
        var metadata = new List<string>();
        if (!string.IsNullOrWhiteSpace(word.Language))
            metadata.Add(word.Language.Trim());
        metadata.Add(word.AssociatedResources.Count == 0 ? text("Vocabulary_OrphanedBadge")
            : string.Format(CultureInfo.CurrentCulture, text("Vocabulary_ResourcesCount"),
                word.AssociatedResources.Count));
        if (!string.IsNullOrWhiteSpace(word.Lemma))
            metadata.Add(word.Lemma);
        if (!string.IsNullOrWhiteSpace(word.Tags))
            metadata.AddRange(word.Tags.Split(',',
                StringSplitOptions.TrimEntries |
                StringSplitOptions.RemoveEmptyEntries).Take(3));
        return $"{text(word.EncodingLabel switch {
            "Strong" => "Vocabulary_Strong",
            "Good" => "Vocabulary_Good",
            _ => "Vocabulary_Basic"
        })} · {string.Join(" · ", metadata)}";
    }

    internal static string StatusKey(NativeVocabularyEntry word) =>
        word.IsKnown ? "Vocabulary_Known" : word.Status switch {
            LearningStatus.Learning => "Vocabulary_Learning",
            LearningStatus.Known => "Vocabulary_Known",
            _ => "Vocabulary_Unknown"
        };
}
