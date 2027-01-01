using SentenceStudio.Native.Features.Lookups;
using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Common;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The Vocabulary list (source Features/Vocabulary/VocabularyListView, phone layout) on the
/// shared <see cref="VocabularyBrowser"/>.
/// </summary>
/// <remarks>
/// The toolbar filter menu, the select-mode actions menu and the system confirmation dialogs
/// are as the source does. The system search field carries the filters as tokens, a row swipes
/// left for Delete, and the count is the navigation subtitle.
/// </remarks>
internal sealed class VocabularyListComponent(AppController controller) : Component
{
    private const string Prefix = "native.vocabulary";
    // The Add Tags and filter chooser sheet (source bulkTagsInput and Chooser).
    private const string SheetId = "native.vocabulary.dialog";

    /// <summary>Source VocabularyListView.InlineValueLimit: a longer filter opens the chooser.</summary>
    internal const int InlineValueLimit = 30;

    /// <summary>Source VocabularyListView.ChooserRowLimit: the chooser's search finds the rest.</summary>
    internal const int ChooserRowLimit = 100;

    protected override Element Body()
    {
        var text = AppController.Text;
        var browser = controller.Vocabulary;
        if (browser is null)
            return Dialogs(null, null, null, () => { }, () => { }, () => { }, () => { }, () => { }, () => { },
                new Sheet(SheetId)
                {
                    Children = [new Toolbar(Prefix + ".toolbar")
                    {
                        Children = [new Form(Prefix + ".screen") { TitleDisplayMode = "inline", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Page.Light, RowBackgroundDark = AppColors.Page.Dark, Title = text("Vocabulary_Title") }]
                    }],
                });
        var state = browser.ListState;
        var ready = !state.Loading && !state.Blocked && state.ErrorKey is null;
        var sections = new List<Section>();

        sections.Add(new Section(Prefix + ".list") { Children = [.. Results(state, browser, text)] });

        var page = new Microsoft.SwiftUI.Elements.List(Prefix + ".screen")
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            // Source WithNavigationSubtitle: the count under the title.
            NavigationSubtitle = browser.ListSubtitle(state),
            // Source BrowserPage.PageSearch: the system search field with the menu's filters as
            // tokens. No search while the owner is unknown, as the source does.
            SearchEnabled = !state.Blocked,
            // Source BrowserPage.SingleColumn: a plain native List, its search in the bottom
            // bar with the toolbar kept usable while searching.
            SearchPlacement = controller.LibrarySearchPlacement,
            SearchKeepsToolbar = true,
            SearchText = state.Filters.FieldText,
            SearchPrompt = text("Vocabulary_SearchPlaceholder"),
            SearchTokens = [.. SearchTokens(state, text)],
            SearchChanged = browser.SearchField,
            SearchTokensChanged = ids => browser.KeepChips(ids.Length == 0 ? [] : ids.Split(';')),
            Children = [.. sections.SelectMany(section => section.Children)],
        }.ListStyle(Microsoft.SwiftUI.Elements.ListStyle.Plain)
            .NavigationTitle(text("Vocabulary_Title"));
        var toolbar = new List<Element> { page };
        toolbar.AddRange(ToolbarActions(state, browser, ready, text).Select((action, index) =>
            new ToolbarItem($"{Prefix}.toolbar.action.{index}")
            {
                Placement = "primaryAction", Children = [action]
            }));
        return Dialogs(browser.ListDeleteMessage, browser.StartOverSelectedMessage,
            browser.BulkDeleteMessage,
            () => controller.RunVocabulary(browser.ConfirmListDeleteAsync), browser.CancelListDelete,
            () => controller.RunVocabulary(browser.ConfirmStartOverSelectedAsync), browser.CancelStartOverSelected,
            () => controller.RunVocabulary(browser.ConfirmBulkDeleteAsync), browser.CancelBulkDelete,
            Sheet(browser, text, new Toolbar(Prefix + ".toolbar") { Children = [.. toolbar] }));
    }

    // ------------------------------------------------------------------ toolbar

    private IEnumerable<Element> ToolbarActions(VocabularyBrowserList state,
        AppVocabularyBrowser browser, bool ready, Func<string, string> text)
    {
        if (state.Selecting)
        {
            yield return SelectActions(state, browser, text);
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
        // Source VocabularyListView: Recent lookups before Clean Up Duplicates.
        yield return new ActionButton(RecentLookupsAccess.Open)
        {
            TintLight = AppColors.Text.Light,
            TintDark = AppColors.Text.Dark,
            Title = text("Lookups_Title"),
            Symbol = "clock.arrow.circlepath",
            AccessibilityText = text("Lookups_Title"),
            Action = controller.OpenRecentLookups,
        };
        yield return new ActionButton(Prefix + ".duplicates.open")
        {
            TintLight = AppColors.Text.Light,
            TintDark = AppColors.Text.Dark,
            Title = text("Vocabulary_DuplicatesCleanUp"),
            Symbol = "square.on.square",
            Action = controller.OpenVocabularyDuplicates,
        };
        yield return FilterMenu(state, browser, text);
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
    /// Source BrowserPage.FilterMenu "native.vocabulary.filters.open": Sort, one submenu per
    /// filter (a chooser button for a long one), and Clear All Filters after a divider. The
    /// symbol is filled while a filter is on.
    /// </summary>
    private static Menu FilterMenu(VocabularyBrowserList state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var children = new List<Element>
        {
            new Section(Prefix + ".sort")
            {
                Title = text("Vocabulary_SortLabel"),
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
                SystemFont = true,
                Title = text(filter.LabelKey),
                Style = "menu",
                Options = [.. options],
                Selection = selected,
                Changed = value => browser.ChangeWideFilter(filter.Type,
                    string.IsNullOrEmpty(value) ? null : value),
            });
        }
        // A section in a menu draws the source's divider.
        children.Add(new Section(Prefix + ".filters.clear.section")
        {
            Children = [new ActionButton(Prefix + ".filters.clear")
            {
                Title = text("Vocabulary_ClearFilters"),
                IsEnabled = state.Filters.HasActiveFilters,
                Action = browser.ClearFilters,
            }],
        });
        return new Menu(Prefix + ".filters.open")
        {
            Title = text("Vocabulary_Filters"),
            Symbol = state.Filters.HasActiveFilters
                ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle",
            IconOnly = true,
            Children = [.. children],
        };
    }

    private static ActionButton SortButton(string sort, string labelKey,
        VocabularyBrowserList state, AppVocabularyBrowser browser, Func<string, string> text) =>
        new($"{Prefix}.sort.{sort}")
        {
            Title = state.SortField == sort
                ? $"{text(labelKey)} {(state.SortDescending ? "↓" : "↑")}" : text(labelKey),
            Action = () => browser.SetSort(sort),
        };

    /// <summary>
    /// Source "native.vocabulary.select.actions": Set Status (a titled section), Set Language
    /// (a submenu), then Add Tags and Delete for the chosen words.
    /// </summary>
    private Menu SelectActions(VocabularyBrowserList state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var marks = new List<Element>();
        void Add(VocabularyLearnerAction action, string id, string symbol) =>
            marks.Add(new ActionButton($"{Prefix}.select.{id}")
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
        return new Menu(Prefix + ".select.actions")
        {
            Title = text("NativeVocabulary_BulkActions"),
            Symbol = "ellipsis.circle",
            IconOnly = true,
            Children =
            [
                new Section(Prefix + ".select.status")
                {
                    Title = text("Vocabulary_BulkActionSetStatus"),
                    Children = [.. marks],
                },
                new Picker(Prefix + ".select.language")
                {
                    SystemFont = true,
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
                },
                new Section(Prefix + ".select.more")
                {
                    Children =
                    [
                        new ActionButton(Prefix + ".select.tags")
                        {
                            Title = text("Vocabulary_BulkActionAddTags"),
                            Symbol = "tag",
                            Action = browser.OpenTagEntry,
                        },
                        new ActionButton(Prefix + ".select.delete")
                        {
                            Title = text("Vocabulary_BulkActionDelete"),
                            Symbol = "trash",
                            Role = "destructive",
                            TintLight = controller.Appearance.DangerButtonFill.Light,
                            TintDark = controller.Appearance.DangerButtonFill.Dark,
                            Action = browser.RequestBulkDelete,
                        },
                    ],
                },
            ],
        };
    }

    // ------------------------------------------------------------------ results

    private IEnumerable<Element> Results(VocabularyBrowserList state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        if (state.Loading)
        {
            yield return new Progress(Prefix + ".status") { Title = string.Empty, AccessibilityText = text("Common_Loading") };
            yield break;
        }
        if (state.Blocked || state.ErrorKey is not null)
        {
            yield return style.Text(Prefix + ".status", text(state.ErrorKey ?? "Vocabulary_NoActiveProfile"),
                TextRole.Body1, AppTextTone.Danger);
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
            yield return style.Text(Prefix + ".feedback", state.Feedback, TextRole.Body2,
                state.FeedbackWarning ? AppTextTone.Danger : AppTextTone.Body);
        if (state.FilteredWords.Count == 0)
        {
            yield return new Surface(Prefix + ".empty.message")
            {
                PaddingTop = 48,
                PaddingLeading = 48,
                PaddingBottom = 48,
                PaddingTrailing = 48,
                FlexibleWidth = true,
                Alignment = "center",
                FrameAlignment = "center",
                Children = [style.Text(Prefix + ".status", text(state.Catalog.Words.Count == 0
                    ? "Vocabulary_NoWordsYet" : "Vocabulary_NoMatchFilter"),
                    TextRole.Body1, AppTextTone.Secondary)],
            };
            if (state.Catalog.Words.Count == 0)
                // Source VocabularyListView.cs:623: style.PrimaryButton. The released app shows it at
                // the row's leading edge (measured), so its row separator follows the label text.
                yield return new Surface(Prefix + ".empty.add.row")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    RowBackgroundHidden = true,
                    Children = [style.Button(Prefix + ".empty.add", text("Vocabulary_AddFirstWord"),
                        controller.AddVocabularyWord)],
                };
            yield break;
        }
        foreach (var word in state.ShownWords)
        {
            if (state.Selecting)
                yield return SelectRow(word, state.Selected.Contains(word.Id), browser, text);
            else
                yield return ListRow(word, browser, text);
        }
        if (state.HiddenWordCount > 0)
            yield return new ActionButton(Prefix + ".loadMore")
            {
                Title = text("Common_LoadMore"),
                Action = browser.ShowMoreRows,
            };
    }

    private Element ListRow(NativeVocabularyEntry word, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var id = $"{Prefix}.card.{word.Id}";
        var status = text(StatusKey(word));
        // Source Views.SwipeRow: swipe left for Delete, red but not destructive because it asks
        // first. Its button keeps the source ID "{id}.delete".
        // Swipe right for Study This: Choose My Own with the word's resources. A word in no
        // resource has nothing Choose My Own can study.
        Element row = new Button(id)
        {
            AccessibilityText = $"{word.TargetTerm}, {word.NativeTerm}, {text(WordSources.TextKey(word.Source))}, {status}",
            Action = () => controller.OpenVocabularyWord(word.Id),
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    .. controller.LibraryRowsStack ? Array.Empty<Element>() : [SourceMark(style, id, word), AppStyle.Glyph(id + ".icon", word.LexicalUnitType switch
                    {
                        LexicalUnitType.Phrase => "text.quote",
                        LexicalUnitType.Sentence => "text.alignleft",
                        _ => "textformat"
                    }, imageScale: AppStyle.SourceImageScale)],
                    new Surface(id + ".terms")
                    {
                        Alignment = "leading",
                        Spacing = 2,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children =
                        [
                            TermLine(style, id, word, status),
                            style.Text(id + ".native", word.NativeTerm, TextRole.Body2,
                                AppTextTone.Secondary, lineLimit: controller.LibraryRowsStack ? 0 : 1),
                            style.Text(id + ".details", Details(word, text), TextRole.Small,
                                AppTextTone.Secondary, lineLimit: controller.LibraryRowsStack ? 0 : 2),
                        ],
                    },
                ],
            }],
        };
        if (word.AssociatedResources.Count > 0)
            row = row.SwipeActions(HorizontalEdge.Leading, false,
                AppSwipe.Action(id + ".study", text("Library_StudyThis"), "graduationcap",
                    controller.Appearance.SwipeFill.Light, controller.Appearance.SwipeFill.Dark,
                    () => controller.StudyResources(browser.StudyResourceIds(word.Id))));
        return row.SwipeActions(HorizontalEdge.Trailing, false,
            AppSwipe.Action(id + ".delete", text("Common_Delete"), "trash",
                controller.Appearance.DangerButtonFill.Light, controller.Appearance.DangerButtonFill.Dark,
                () => browser.RequestListDelete(word.Id)));
    }

    private Element SourceMark(AppStyle style, string id, NativeVocabularyEntry word) =>
        AppSourceMark.Word(id + ".source", word.Source, word.IsKnown, controller.Appearance, style.TextScale);

    // The word with its status at the end of the same line, so the lines under it have the row's width.
    // In a stacked row the status is under the word, and where it came from stands beside the word itself.
    private Element TermLine(AppStyle style, string id, NativeVocabularyEntry word, string status)
    {
        var stack = controller.LibraryRowsStack;
        Element term = style.Text(id + ".target", word.TargetTerm, TextRole.ListTitle, lineLimit: stack ? 0 : 1);
        Element mark = new Surface(id + ".status.frame")
        {
            FixedWidth = !stack,
            Children = [style.Text(id + ".status", status, TextRole.Small, word.IsKnown ? AppTextTone.Success : AppTextTone.Secondary)],
        };
        return stack ? new VStack(id + ".first") { Alignment = HorizontalAlignment.Leading, Children = [new HStack(id + ".first.word") { Children = [SourceMark(style, id, word), term] }, mark] }
            : new HStack(id + ".first")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children = [term, new Spacer(id + ".first.spacer"), mark],
            };
    }

    private Element SelectRow(NativeVocabularyEntry word, bool selected, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var id = $"{Prefix}.select.{word.Id}";
        return new Button(id)
        {
            AccessibilityText = $"{word.TargetTerm}, {word.NativeTerm}, {text(WordSources.TextKey(word.Source))}, {text(StatusKey(word))}",
            AccessibilitySelected = selected,
            Action = () => browser.ToggleSelected(word.Id),
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    new AppSymbol(id + ".mark")
                    {
                        Name = selected ? "checkmark.circle.fill" : "circle",
                        ImageScale = AppStyle.SourceImageScale,
                        ColorLight = AppColors.PrimaryText.Light,
                        ColorDark = AppColors.PrimaryText.Dark,
                        Size = 17 * style.TextScale,
                    },
                    new Surface(id + ".terms")
                    {
                        Alignment = "leading",
                        Spacing = 2,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children =
                        [
                            TermLine(style, id, word, text(StatusKey(word))),
                            style.Text(id + ".native", word.NativeTerm, TextRole.Body2,
                                AppTextTone.Secondary, lineLimit: controller.LibraryRowsStack ? 0 : 1),
                        ],
                    },
                ],
            }],
        };
    }

    // ------------------------------------------------------------------ dialogs

    /// <summary>
    /// Source DeleteConfirmation and the select-mode Start Over and Delete dialogs: the system
    /// confirmation dialogs, always there (so the root key stays the same), each shown while
    /// its request waits.
    /// </summary>
    private static ConfirmationDialog Dialogs(string? deleteMessage, string? startOverMessage,
        string? bulkDeleteMessage, Action confirmDelete, Action cancelDelete,
        Action confirmStartOver, Action cancelStartOver, Action confirmBulkDelete,
        Action cancelBulkDelete, Element page) =>
        SkillsListComponent.Confirmation(Prefix + ".delete", deleteMessage, confirmDelete,
            cancelDelete,
            SkillsListComponent.Confirmation(Prefix + ".select.start-over", startOverMessage,
                confirmStartOver, cancelStartOver,
                SkillsListComponent.Confirmation(Prefix + ".select.delete", bulkDeleteMessage,
                    confirmBulkDelete, cancelBulkDelete, page),
                AppController.Text("Vocabulary_StartOver")));

    /// <summary>
    /// The Add Tags entry and the long filter's chooser: one sheet over the page, its content
    /// chosen by what is open. A swipe down cancels.
    /// </summary>
    private Sheet Sheet(AppVocabularyBrowser browser, Func<string, string> text, Element page)
    {
        Element? destination = null;
        var detents = "medium";
        Action dismissed = () => { };
        if (browser.IsTagEntryOpen)
        {
            destination = TagEntry(browser, text);
            dismissed = browser.CancelTagEntryLater;
        }
        else if (browser.Chooser is { } chooser)
        {
            destination = Chooser(chooser, browser, text);
            detents = "medium,large";
            dismissed = browser.CancelChooser;
        }
        return new Sheet(SheetId)
        {
            Destination = destination,
            Detents = detents,
            DragIndicator = "visible",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    dismissed();
            },
            Children = [page],
        };
    }

    /// <summary>Source bulkTagsInput: the one field, Cancel and Add (off until a tag is typed).</summary>
    private static Element TagEntry(AppVocabularyBrowser browser, Func<string, string> text) =>
        new NavigationStack(Prefix + ".select.tags.sheet")
        {
            Children = [new Toolbar(Prefix + ".select.tags.toolbar")
            {
                Children =
                [
                    new Form(Prefix + ".select.tags.screen")
                    {
                        TitleDisplayMode = "inline",
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        RowBackgroundLight = AppColors.Card.Light,
                        RowBackgroundDark = AppColors.Card.Dark,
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
    private Element Chooser(VocabularyFilterChoice filter, AppVocabularyBrowser browser,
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
        return new NavigationStack(Prefix + ".chooser")
        {
            Children = [new Toolbar(Prefix + ".chooser.toolbar")
            {
                Children =
                [
                    new Form(Prefix + ".chooser.screen")
                    {
                        TitleDisplayMode = "inline",
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        // Source BrowserPage.NativeList: ListRowSurface, the page colour (R8-9).
                        RowBackgroundLight = AppColors.Page.Light,
                        RowBackgroundDark = AppColors.Page.Dark,
                        Title = text(filter.LabelKey),
                        // Source Views.Searchable "native.vocabulary.chooser.search".
                        SearchEnabled = true,
                        SearchText = browser.ChooserQuery,
                        SearchChanged = browser.SearchChooser,
                        Children = [new Section(Prefix + ".chooser.list") { Children = [.. rows] }],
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

    private Element ChooserRow(string title, string? value, bool selected, string id,
        AppVocabularyBrowser browser)
    {
        var key = $"{Prefix}.chooser.option.{id}";
        var label = new List<Element> { new Text(key + ".title") { Value = title }, new Spacer(key + ".spacer") };
        if (selected)
            label.Add(new AppSymbol(key + ".check")
            {
                Name = "checkmark",
                ImageScale = AppStyle.SourceImageScale,
                ColorLight = AppColors.Text.Light,
                ColorDark = AppColors.Text.Dark,
                Size = 17 * controller.PageStyle.TextScale,
            });
        return new Button(key)
        {
            AccessibilityText = title,
            AccessibilitySelected = selected,
            Action = () => browser.ChooseValue(value),
            Children = [new HStack(key + ".label") { Children = [.. label] }],
        };
    }

    // ------------------------------------------------------------------ text

    /// <summary>
    /// Source VocabularyListView.SearchTokens: the filters chosen from the menu (or restored),
    /// each named with its value as the menu names it.
    /// </summary>
    private static List<SearchToken> SearchTokens(VocabularyBrowserList state, Func<string, string> text)
    {
        if (state.Filters.ChipFilters.Count == 0)
            return [];
        var choices = FilterChoices(state, text);
        return state.Filters.ChipFilters.Select(filter =>
            {
                var choice = choices.FirstOrDefault(item =>
                    item.Type.Equals(filter.Type, StringComparison.OrdinalIgnoreCase));
                var known = choice?.Values.Any(value =>
                    value.Equals(filter.Value, StringComparison.OrdinalIgnoreCase)) == true;
                var title = known && choice!.ValueLabel is { } name ? name(filter.Value) : filter.Value;
                return new SearchToken { Identifier = VocabularyFilterState.TokenId(filter), Title = title };
            })
            .DistinctBy(token => token.Identifier)
            .ToList();
    }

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
                ["known", "learning", "unknown", SearchQueryParser.StatusNotKnown], value => text(value switch {
                    "known" => "Vocabulary_Known",
                    "learning" => "Vocabulary_Learning",
                    SearchQueryParser.StatusNotKnown => "Mountain_NotKnown",
                    _ => "Vocabulary_Unknown"
                })),
            new("source", "WordSource_Label", "WordSource_All", [.. WordSources.All, WordSources.Unsorted],
                value => text(WordSources.TextKey(value)))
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
        var source = WordSources.ShortTextKey(word.Source) is { } key ? text(key) + " · " : string.Empty;
        return $"{source}{text(word.EncodingLabel switch {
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
