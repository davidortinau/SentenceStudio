using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.UI.Graphics;
using AndroidX.Compose.UI.Graphics.Painter;
using SentenceStudio.Common;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Shared.Models;
using Bitmap = Android.Graphics.Bitmap;
using Color = AndroidX.Compose.Color;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Vocabulary (source Vocabulary.razor and VocabularyWordEdit.razor; iOS
/// VocabularyListView and VocabularyWordEditView) on the shared owner-scoped
/// VocabularyBrowser: search, filters (phone sheet, live controls when wide),
/// sort and view mode, lazy word cards, and the word editor with audio, memory
/// aids, progress, history and resource associations.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private sealed record VocabularyRow(string Key, Func<ComposableNode> Content);

    private (byte[] Source, Bitmap? Bitmap) _vocabularyPhoto;

    private ComposableNode RenderVocabulary(AndroidVisualPalette palette) =>
        VocabularyDetail(palette) ?? (_mountainWay.IsWordOpening ? MountainWordLoading(palette) : VocabularyList(palette));

    // The mountain's "Open word" reads the list first; its page is on screen from the start.
    private ComposableNode MountainWordLoading(AndroidVisualPalette palette) => new Column
    {
        Modifier.FillMaxSize().TestTag("native.vocabulary.edit.page"),
        ScreenHeader(Localize("VocabWordEdit_EditTitle"), palette, back: true, backAutomationId: "native.vocabulary.edit.back"),
        new Box { Modifier.Padding(AndroidVisualTheme.PagePadding), StudyLoading("native.vocabulary.edit.status", palette) },
    };

    /// <summary>
    /// What opens above the list: Recent lookups, the word editor, or the duplicate page (as on
    /// iOS; Back returns to the list). Beside the list in the Library split view; null when none is open.
    /// </summary>
    private ComposableNode? VocabularyDetail(AndroidVisualPalette palette)
    {
        var vocabulary = _vocabulary;
        if (IsRecentLookupsShown)
            return RecentLookupsPage(palette);
        if (vocabulary is { IsFormOpen: true })
            return VocabularyWordPage(vocabulary, palette);
        if (vocabulary?.DuplicatePanel is { } duplicates)
            return VocabularyDuplicatesPage(vocabulary, duplicates, palette);
        return null;
    }

    /// <summary>The word list with its filter sheet and the dialogs it asks with.</summary>
    private ComposableNode VocabularyList(AndroidVisualPalette palette)
    {
        var vocabulary = _vocabulary;
        var page = VocabularyListPage(vocabulary, palette);
        if (vocabulary is { IsPhoneFilterPresented: true })
            return new Box { Modifier.FillMaxSize(), page, VocabularyFilterSheet(vocabulary, palette) };
        // Delete for the chosen words asks first (source bulkConfirmDeleteMessage).
        if (vocabulary?.BulkDeleteMessage is { } bulkDelete)
        {
            var confirm = new TextButton(() => RunMoreOnUi(vocabulary.ConfirmBulkDeleteAsync), enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.delete.confirm"),
            };
            confirm.Add(new Text(Localize("Common_Delete")) { Color = palette.Danger });
            var cancel = new TextButton(vocabulary.CancelBulkDelete, enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.delete.cancel"),
            };
            cancel.Add(new Text(Localize("Common_Cancel")));
            return new Box
            {
                Modifier.FillMaxSize(),
                page,
                new AndroidX.Compose.AlertDialog(vocabulary.CancelBulkDelete)
                {
                    Modifier = Modifier.TestTag("native.vocabulary.select.delete.dialog"),
                    Title = new Text(Localize("Vocabulary_BulkConfirmDeleteTitle")),
                    Text = new Text(bulkDelete),
                    ConfirmButton = confirm,
                    DismissButton = cancel,
                },
            };
        }
        // A row's Delete asks first, naming the word (iOS swipe Delete's dialog).
        if (vocabulary?.ListDeleteMessage is { } listDelete)
        {
            var confirm = new TextButton(() => RunMoreOnUi(vocabulary.ConfirmListDeleteAsync), enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.delete.confirm"),
            };
            confirm.Add(new Text(Localize("Common_Delete")) { Color = palette.Danger });
            var cancel = new TextButton(vocabulary.CancelListDelete, enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.delete.cancel"),
            };
            cancel.Add(new Text(Localize("Common_Cancel")));
            return new Box
            {
                Modifier.FillMaxSize(),
                page,
                new AndroidX.Compose.AlertDialog(vocabulary.CancelListDelete)
                {
                    Modifier = PopupWindowSemantics(Modifier.TestTag("native.vocabulary.delete")),
                    Title = new Text(Localize("VocabWordEdit_ConfirmDelete")),
                    Text = new Text(listDelete),
                    ConfirmButton = confirm,
                    DismissButton = cancel,
                },
            };
        }
        // Add Tags: a dialog with the one field (source bulkTagsInput).
        if (vocabulary is { IsTagEntryOpen: true })
        {
            var add = new TextButton(() => RunMoreOnUi(vocabulary.AddTagsToSelectedAsync),
                enabled: vocabulary.CanAddTags)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.tags.add"),
            };
            add.Add(new Text(Localize("Common_Add")));
            var cancel = new TextButton(vocabulary.CancelTagEntry, enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.tags.cancel"),
            };
            cancel.Add(new Text(Localize("Common_Cancel")));
            return new Box
            {
                Modifier.FillMaxSize(),
                page,
                new AndroidX.Compose.AlertDialog(vocabulary.CancelTagEntry)
                {
                    Modifier = Modifier.TestTag("native.vocabulary.select.tags.dialog"),
                    Title = new Text(Localize("Vocabulary_BulkActionAddTags")),
                    Text = new OutlinedTextField(vocabulary.TagDraft, value =>
                    {
                        vocabulary.SetTagDraft(value);
                        RenderMoreNow();
                    }, enabled: true, singleLine: true)
                    {
                        Modifier = Modifier.FillMaxWidth().TestTag("native.vocabulary.select.tags.field")
                            .Semantics(semantics => semantics.ContentDescription(
                                Localize("Vocabulary_BulkAddTagsPlaceholder"))),
                        Placeholder = new Text(Localize("Vocabulary_BulkAddTagsPlaceholder")),
                    },
                    ConfirmButton = add,
                    DismissButton = cancel,
                },
            };
        }
        // Start Over for the chosen words asks first (it sets every one's score to zero).
        if (vocabulary?.StartOverSelectedMessage is { } startOver)
        {
            var confirm = new TextButton(() => RunMoreOnUi(vocabulary.ConfirmStartOverSelectedAsync), enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.start-over.confirm"),
            };
            confirm.Add(new Text(Localize("Vocabulary_StartOver")) { Color = palette.Danger });
            var cancel = new TextButton(vocabulary.CancelStartOverSelected, enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.select.start-over.cancel"),
            };
            cancel.Add(new Text(Localize("Common_Cancel")));
            return new Box
            {
                Modifier.FillMaxSize(),
                page,
                new AndroidX.Compose.AlertDialog(vocabulary.CancelStartOverSelected)
                {
                    Modifier = Modifier.TestTag("native.vocabulary.select.start-over.dialog"),
                    Title = new Text(Localize("Vocabulary_StartOver")),
                    Text = new Text(startOver),
                    ConfirmButton = confirm,
                    DismissButton = cancel,
                },
            };
        }
        return page;
    }

    // ------------------------------------------------------------ List

    private ComposableNode VocabularyListPage(VocabularyBrowser? vocabulary, AndroidVisualPalette palette)
    {
        var state = vocabulary?.ListState;
        var wide = NativeAdaptiveLayout.VocabularyWide(LibraryPageWidthDp);
        var selecting = state is { Selecting: true };
        // Select mode (docs/known-words-plan.md, source bulk edit): the bar counts the chosen
        // words and holds only the status menu, Select All and Done.
        var header = ScreenHeader(selecting
                ? string.Format(CultureInfo.CurrentCulture, Localize("Vocabulary_BulkSelected"),
                    state!.Selected.Count)
                : Localize("Vocabulary_Title"), palette, back: true,
            backAutomationId: "native.vocabulary.back");
        if (selecting && header is TopAppBar selectBar)
            selectBar.Actions = VocabularySelectActions(vocabulary!, state!, palette);
        else if (vocabulary is not null && header is TopAppBar bar)
        {
            var actions = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
            {
                // Recent lookups (decision 4 B): words looked up in Writing and Reading.
                RecentLookupsHeaderAction(palette, enabled: state is { Blocked: false }),
            };
            var ready = state is { Blocked: false, Loading: false };
            // Filters is an icon at every width, so the title keeps its room (iOS departure 61):
            // on a phone it opens the sheet; on a wide page it shows or hides the filter column.
            actions.Add(VocabularyFiltersButton(vocabulary, state, wide, ready, palette));
            if (wide && state is not null)
                actions.Add(VocabularyViewToggle(vocabulary, state, ready, palette));
            actions.Add(VocabularyListMenu(vocabulary, palette, enabled: ready));
            bar.Actions = actions;
        }
        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.vocabulary.page"),
            header,
        };
        var rows = new List<VocabularyRow>();
        if (state is null)
        {
            rows.Add(new("status", () => StatusAlert(Localize("Vocabulary_NoActiveProfile"),
                palette, error: true, automationId: "native.vocabulary.status")));
            page.Add(VocabularyLazyList(rows, wide, listMode: true));
            return page;
        }
        // A wide page: the filter column beside the results, whose search stays above their own
        // scroll (iOS departure 65); a phone: the search, then the results.
        var results = page;
        var columnShown = false;
        if (wide && vocabulary is not null)
        {
            results = new Column
            {
                Modifier.Weight(1f).FillMaxHeight().TestTag("native.vocabulary.results"),
            };
            var body = new Row
            {
                Modifier.FillMaxWidth().Weight(1f),
            };
            if (!state.FilterPanelHidden && !state.Blocked)
            {
                columnShown = true;
                body.Add(VocabularyFilterColumn(vocabulary, state, palette,
                    NativeAdaptiveLayout.VocabularyFilterColumnWidth(LibraryPageWidthDp, WindowFontScale)));
                body.Add(new VerticalDivider { Color = palette.Border });
            }
            body.Add(results);
            page.Add(body);
        }
        var resultsWidth = LibraryPageWidthDp - (columnShown
            ? NativeAdaptiveLayout.VocabularyFilterColumnWidth(LibraryPageWidthDp, WindowFontScale) : 0);

        var search = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag("native.vocabulary.search.row"),
            new OutlinedTextField(state.Filters.CommittedQuery, value =>
            {
                vocabulary!.Search(value);
                RenderMoreNow();
            }, enabled: !state.Blocked, singleLine: true)
            {
                Modifier = Modifier.Weight(1f).TestTag("native.vocabulary.search")
                    .Semantics(semantics => semantics.ContentDescription(
                        Localize("Vocabulary_SearchPlaceholder"))),
                Placeholder = new Text(Localize("Vocabulary_SearchPlaceholder")),
                LeadingIcon = new Icon(Icons.Default.Search, Localize("Vocabulary_SearchPlaceholder"))
                {
                    Modifier = Modifier.Size(20),
                    Tint = palette.SecondaryText,
                },
            },
        };
        if (state.Filters.HasActiveFilters)
        {
            var clear = new IconButton(vocabulary!.ClearFilters, enabled: true)
            {
                Modifier = Modifier.TestTag("native.vocabulary.search.clear")
                    .Semantics(semantics => semantics.ContentDescription(
                        Localize("Vocabulary_ClearFilters"))),
            };
            clear.Add(new Icon(Icons.Default.Clear, Localize("Vocabulary_ClearFilters"))
            {
                Modifier = Modifier.Size(22),
                Tint = palette.Text,
            });
            search.Add(clear);
        }
        // Beside the search, where the title keeps its room.
        if (!selecting)
        {
            var add = new IconButton(() => OpenNewWordFromVocabulary(vocabulary!), enabled: !state.Blocked && !state.Loading)
            {
                Modifier = Modifier.TestTag("native.vocabulary.add")
                    .Semantics(semantics => semantics.ContentDescription(Localize("Library_AddWord"))),
            };
            add.Add(new Icon(Icons.Default.Add, null) { Modifier = Modifier.Size(26), Tint = palette.PrimaryText });
            search.Add(add);
        }
        results.Add(new Column(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8),
            search,
        });

        if (state.Loading)
            rows.Add(new("status", () => new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.vocabulary.status"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize("Common_Loading"), palette, secondary: true),
            }));
        else if (state.Blocked || state.ErrorKey is not null)
        {
            rows.Add(new("status", () => StatusAlert(
                Localize(state.ErrorKey ?? "Vocabulary_NoActiveProfile"), palette, error: true,
                automationId: "native.vocabulary.status")));
            if (!state.Blocked)
                rows.Add(new("retry", () => Action(Localize("Common_Retry"), "native.vocabulary.retry",
                    () => RunMoreOnUi(vocabulary!.ReloadAsync), true, primary: false)));
        }
        else
        {
            if (wide)
                rows.Add(new("counts", () => VocabularyCounts(state, palette)));
            if (!string.IsNullOrWhiteSpace(state.Feedback))
                rows.Add(new("feedback", () => state.FeedbackWarning
                    ? StatusAlert(state.Feedback!, palette, error: true,
                        automationId: "native.vocabulary.feedback")
                    : StatusAlert(state.Feedback!, palette, success: true,
                        automationId: "native.vocabulary.feedback")));
            if (state.FilteredWords.Count == 0)
                rows.Add(new("empty", () =>
                {
                    var message = Body(Localize(state.Catalog.Words.Count == 0
                            ? "Vocabulary_NoWordsYet" : "Vocabulary_NoMatchFilter"), palette,
                        secondary: true, modifier: Modifier.FillMaxWidth().Padding(48)
                            .TestTag("native.vocabulary.status"));
                    message.Align = TextAlign.Center;
                    return message;
                }));
        }
        if (!state.Loading && !state.Blocked && state.ErrorKey is null
            && state.FilteredWords.Count > 0)
        {
            var statusRows = rows.ToArray();
            var listMode = !wide || state.ListMode;
            if (listMode)
            {
                foreach (var word in state.FilteredWords)
                {
                    var item = word;
                    rows.Add(new($"word.{item.Id}", () => VocabularyCard(item, vocabulary!, state, palette)));
                }
                results.Add(VocabularyLazyList(rows, wide, listMode: true));
            }
            else
            {
                if (statusRows.Length > 0)
                {
                    var top = new Column(Arrangement.SpacedBy(10))
                    {
                        Modifier.FillMaxWidth().Padding(horizontal: AndroidVisualTheme.PagePadding),
                    };
                    foreach (var row in statusRows)
                        top.Add(row.Content());
                    results.Add(top);
                }
                var columns = NativeAdaptiveLayout.VocabularyCardColumns(resultsWidth, WindowFontScale, listMode: false);
                results.Add(new LazyVerticalGrid<NativeVocabularyEntry>(GridCells.Fixed(columns),
                    state.FilteredWords.ToArray(), word => VocabularyCard(word, vocabulary!, state, palette))
                {
                    Key = word => word.Id,
                    Modifier = Modifier.FillMaxWidth().Weight(1f)
                        .Padding(horizontal: AndroidVisualTheme.PagePadding)
                        .TestTag("native.vocabulary.cards"),
                    VerticalArrangement = Arrangement.SpacedBy(12),
                    HorizontalArrangement = Arrangement.SpacedBy(12),
                });
            }
            return page;
        }
        results.Add(VocabularyLazyList(rows, wide, listMode: true));
        return page;
    }

    private static ComposableNode VocabularyLazyList(List<VocabularyRow> rows, bool wide, bool listMode) =>
        new LazyColumn<VocabularyRow>(rows, row => row.Content())
        {
            Key = row => row.Key,
            Modifier = Modifier.FillMaxWidth().Weight(1f)
                .Padding(horizontal: AndroidVisualTheme.PagePadding)
                .TestTag("native.vocabulary.cards"),
            VerticalArrangement = Arrangement.SpacedBy(12),
        };

    /// <summary>The total and status counts above the results, one row that scrolls sideways when it does not fit.</summary>
    private ComposableNode VocabularyCounts(VocabularyBrowserList state, AndroidVisualPalette palette) =>
        new Composed(composer =>
        {
            var words = state.FilteredWords;
            var stats = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().HorizontalScroll(composer.Remember(() => new AndroidX.Compose.ScrollState()))
                    .TestTag("native.vocabulary.stats"),
            };
            stats.Add(Caption(string.Format(CultureInfo.CurrentCulture, Localize("Vocabulary_StatsTotal"),
                words.Count, state.Catalog.Words.Count), palette));
            foreach (var (key, count) in new (string, int)[]
            {
                ("Vocabulary_StatsUnknown", words.Count(word => word.Status == LearningStatus.Unknown)),
                ("Vocabulary_StatsLearning", words.Count(word => word.Status == LearningStatus.Learning)),
                ("Vocabulary_StatsKnown", words.Count(word => word.Status == LearningStatus.Known)),
            })
                stats.Add(Caption(string.Format(CultureInfo.CurrentCulture, Localize(key), count), palette));
            return stats;
        });

    /// <summary>
    /// The wide page's filter column (iOS departures 64-65): Sort first, then every filter, applied
    /// at once, and Clear All Filters while one is on. It scrolls on its own.
    /// </summary>
    private ComposableNode VocabularyFilterColumn(VocabularyBrowser vocabulary, VocabularyBrowserList state,
        AndroidVisualPalette palette, double width) =>
        new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState());
            var column = new Column(Arrangement.SpacedBy(12))
            {
                Modifier.Width((int)Math.Round(width)).FillMaxHeight().VerticalScroll(scroll)
                    .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8)
                    .TestTag("native.vocabulary.filters.panel"),
                VocabularySort("native.vocabulary.sort", state.SortField, state.SortDescending,
                    vocabulary.SetSort, palette),
            };
            foreach (var field in VocabularyFilterFields(vocabulary, state, palette, live: true))
                column.Add(field);
            if (state.Filters.HasActiveFilters)
                column.Add(Action(Localize("Vocabulary_ClearAllFilters"), "native.vocabulary.filters.clear",
                    vocabulary.ClearFilters, true, primary: false));
            return column;
        });

    /// <summary>Added or Updated, the chosen one with its direction; choosing it again turns the direction (source).</summary>
    private ComposableNode VocabularySort(string tag, string field, bool descending, Action<string> choose,
        AndroidVisualPalette palette)
    {
        string Label(string key, string value) => field == value
            ? $"{Localize(key)} {(descending ? "↓" : "↑")}" : Localize(key);
        return new Column(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth(),
            Caption(Localize("Vocabulary_SortLabel"), palette),
            MoreSegments(tag,
                [
                    ("added", Label("Vocabulary_SortAdded", "added")),
                    ("updated", Label("Vocabulary_SortUpdated", "updated")),
                ], field, choose, true, allowReselect: true),
        };
    }

    /// <summary>
    /// The toolbar's Filters: the sheet on a phone, the filter column's show or hide on a wide
    /// page (selected while shown; remembered per learner). Tinted while a search or filter is on.
    /// </summary>
    private ComposableNode VocabularyFiltersButton(VocabularyBrowser vocabulary, VocabularyBrowserList? state,
        bool wide, bool enabled, AndroidVisualPalette palette)
    {
        var label = Localize("Vocabulary_Filters");
        var active = state?.Filters.HasActiveFilters == true;
        var description = active
            ? $"{label} ({state!.Filters.ActiveFilterCount})" : label;
        var icon = new Icon(Resource.Drawable.ic_filter_list, null)
        {
            Modifier = Modifier.Size(24),
            Tint = active ? palette.PrimaryText : palette.Text,
        };
        if (!wide)
        {
            var open = new IconButton(vocabulary.OpenPhoneFilters, enabled: enabled)
            {
                Modifier = Modifier.TestTag("native.vocabulary.filters.open")
                    .Semantics(semantics => semantics.ContentDescription(description)),
            };
            open.Add(icon);
            return open;
        }
        var shown = state is { FilterPanelHidden: false };
        var toggle = new IconToggleButton(shown, _ => vocabulary.ToggleFilterPanel(), enabled: enabled)
        {
            Modifier = Modifier.TestTag("native.vocabulary.filters.open")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(description);
                    semantics.Selected(shown);
                }),
        };
        toggle.Add(icon);
        return toggle;
    }

    /// <summary>Grid or list as one button showing the layout a tap switches to (iOS departure 62).</summary>
    private ComposableNode VocabularyViewToggle(VocabularyBrowser vocabulary, VocabularyBrowserList state,
        bool enabled, AndroidVisualPalette palette)
    {
        var label = Localize(state.ListMode ? "Vocabulary_GridView" : "Vocabulary_ListView");
        var button = new IconButton(() => vocabulary.SetListMode(!state.ListMode), enabled: enabled)
        {
            Modifier = Modifier.TestTag("native.vocabulary.view.toggle")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        button.Add(state.ListMode
            ? new Icon(Resource.Drawable.ic_grid_view, null) { Modifier = Modifier.Size(24), Tint = palette.Text }
            : new Icon(Icons.AutoMirrored.Default.List, null) { Modifier = Modifier.Size(24), Tint = palette.Text });
        return button;
    }

    private ComposableNode VocabularyCard(NativeVocabularyEntry word, VocabularyBrowser vocabulary,
        VocabularyBrowserList list, AndroidVisualPalette palette)
    {
        var status = Localize(VocabularyStatusKey(word));
        var source = Localize(WordSources.TextKey(word.Source));
        var metadata = new List<string>();
        // As on iOS: the word's language before its resources.
        if (!string.IsNullOrWhiteSpace(word.Language))
            metadata.Add(word.Language.Trim());
        metadata.Add(word.AssociatedResources.Count == 0
            ? Localize("Vocabulary_OrphanedBadge")
            : string.Format(CultureInfo.CurrentCulture, Localize("Vocabulary_ResourcesCount"),
                word.AssociatedResources.Count));
        if (!string.IsNullOrWhiteSpace(word.Lemma))
            metadata.Add(word.Lemma);
        if (!string.IsNullOrWhiteSpace(word.Tags))
            metadata.AddRange(word.Tags.Split(',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3));
        var from = WordSources.ShortTextKey(word.Source) is { } key ? Localize(key) + " · " : string.Empty;
        var details = $"{from}{Localize(EncodingKey(word.EncodingLabel))} · {string.Join(" · ", metadata)}";
        var badge = new Surface
        {
            Modifier = Modifier.TestTag($"native.vocabulary.card.{word.Id}.status"),
            Shape = Shape.RoundedCorners(12),
            Color = word.IsKnown ? palette.Success : palette.Elevated,
        };
        badge.Add(new Text(status)
        {
            Modifier = Modifier.Padding(horizontal: 10, vertical: 4),
            Color = word.IsKnown ? palette.OnSuccess : palette.Text,
            FontSize = palette.Sp(AndroidVisualTheme.CaptionSize),
        });
        var target = Heading(word.TargetTerm, palette, 20,
            Modifier.TestTag($"native.vocabulary.card.{word.Id}.target"));
        var id = word.Id;
        // In select mode a tap (or the checkbox) chooses the word instead of opening it.
        var selecting = list.Selecting;
        var selected = selecting && list.Selected.Contains(id);
        var card = new Surface
        {
            Modifier = Modifier.FillMaxWidth()
                .Clip(Shape.RoundedCorners(AndroidVisualTheme.CardRadius))
                .Clickable(selecting
                    ? () => vocabulary.ToggleSelected(id)
                    : () => UnderNewWord(() => RunMoreOnUi(() => vocabulary.OpenWordAsync(id))))
                .TestTag($"native.vocabulary.card.{word.Id}")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription($"{word.TargetTerm}, {word.NativeTerm}, {source}, {status}");
                    semantics.Role(selecting ? SemanticsRole.Checkbox : SemanticsRole.Button);
                    if (selecting)
                        semantics.Selected(selected);
                }),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        var heading = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.Top)
        {
            Modifier.FillMaxWidth(),
        };
        if (selecting)
            heading.Add(new Checkbox(@checked: selected,
                onCheckedChange: _ => vocabulary.ToggleSelected(id), enabled: !list.Marking)
            {
                Modifier = Modifier.TestTag($"native.vocabulary.select.{id}")
                    .Semantics(semantics => semantics.ContentDescription(word.TargetTerm)),
            });
        else
            heading.Add(new Box { Modifier.Padding(top: 6), SourceMark(word.Source, word.IsKnown, palette) });
        // In very large text the status goes under the word, which has the row.
        var stack = NativeAdaptiveLayout.RowsStack(LibraryPageWidthDp, WindowFontScale);
        heading.Add(new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f),
            target,
            Body(word.NativeTerm, palette, secondary: true,
                modifier: Modifier.TestTag($"native.vocabulary.card.{word.Id}.native")),
            stack ? badge : null,
        });
        if (!stack)
            heading.Add(badge);
        if (!selecting)
            heading.Add(VocabularyRowActions(word, vocabulary, palette));
        card.Add(new Column(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .Padding(AndroidVisualTheme.CardPadding),
            heading,
            Caption(details, palette, $"native.vocabulary.card.{word.Id}.details"),
        });
        return card;
    }

    /// <summary>
    /// A row's actions (iOS swipe Study This and Delete) in its overflow menu: Study This, for
    /// a word in a resource, opens Study's Choose My Own with the word's resources; Delete
    /// asks first.
    /// </summary>
    private ComposableNode VocabularyRowActions(NativeVocabularyEntry word,
        VocabularyBrowser vocabulary, AndroidVisualPalette palette)
    {
        var id = word.Id;
        var tag = $"native.vocabulary.card.{id}";
        var key = $"vocabulary.row.{id}";
        var label = $"{word.TargetTerm}, {Localize("More")}";
        var more = new IconButton(() => UnderNewWord(() => ToggleMoreMenu(key)), enabled: true)
        {
            Modifier = Modifier.TestTag(tag + ".more")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        more.Add(new Icon(Icons.Default.MoreVert, label)
        {
            Modifier = Modifier.Size(22),
            Tint = palette.SecondaryText,
        });
        var menu = PopupMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu);
        if (word.AssociatedResources.Count > 0)
            menu.Add(new DropdownMenuItem(text: new Text(Localize("Library_StudyThis")), onClick: () =>
            {
                CloseMoreMenu();
                StudyResources(vocabulary.StudyResourceIds(id));
            })
            {
                Modifier = Modifier.TestTag(tag + ".study"),
            });
        menu.Add(new DropdownMenuItem(
            text: new Text(Localize("Common_Delete")) { Color = palette.Danger }, onClick: () =>
        {
            CloseMoreMenu();
            vocabulary.RequestListDelete(id);
        })
        {
            Modifier = Modifier.TestTag(tag + ".delete"),
        });
        return new Box { more, menu };
    }

    private static string VocabularyStatusKey(NativeVocabularyEntry word) =>
        word.IsKnown ? "Vocabulary_Known" : word.Status switch
        {
            LearningStatus.Learning => "Vocabulary_Learning",
            LearningStatus.Known => "Vocabulary_Known",
            _ => "Vocabulary_Unknown"
        };

    private static string EncodingKey(string encoding) => encoding switch
    {
        "Strong" => "Vocabulary_Strong",
        "Good" => "Vocabulary_Good",
        _ => "Vocabulary_Basic"
    };

    // ------------------------------------------------------------ Filters

    private ComposableNode VocabularyFilterSheet(VocabularyBrowser vocabulary, AndroidVisualPalette palette) =>
        new Composed(composer => VocabularyFilterSheet(vocabulary, palette,
            composer.Remember(() => new AndroidX.Compose.ScrollState())));

    private ComposableNode VocabularyFilterSheet(VocabularyBrowser vocabulary, AndroidVisualPalette palette,
        AndroidX.Compose.ScrollState scroll)
    {
        var state = vocabulary.ListState;
        var sheet = new ModalBottomSheet(onDismissRequest: vocabulary.CancelPhoneFilters)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.vocabulary.filters.sheet")),
        };
        var close = new IconButton(vocabulary.CancelPhoneFilters, enabled: true)
        {
            Modifier = Modifier.TestTag("native.vocabulary.filters.close")
                .Semantics(semantics => semantics.ContentDescription(Localize("Common_Close"))),
        };
        close.Add(new Icon(Icons.Default.Close, Localize("Common_Close"))
        {
            Modifier = Modifier.Size(22),
            Tint = palette.Text,
        });
        var content = new Column(Arrangement.SpacedBy(14))
        {
            Modifier.FillMaxWidth().VerticalScroll(scroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: AndroidVisualTheme.CardPadding)
                .TestTag("native.vocabulary.filters.sheet.content"),
            new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.vocabulary.filters.heading"),
                Heading(Localize("Vocabulary_Filters"), palette, 20,
                    Modifier.Semantics(semantics => semantics.Heading())),
                close,
            },
        };
        content.Add(VocabularySort("native.vocabulary.sort", state.SheetSortField, state.SheetSortDescending,
            vocabulary.SetSheetSort, palette));
        foreach (var field in VocabularyFilterFields(vocabulary, state, palette, live: false))
            content.Add(field);
        content.Add(Action(Localize("Vocabulary_ClearAllFilters"), "native.vocabulary.filters.clear",
            vocabulary.ClearFilters, true, primary: false));
        content.Add(new Row(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().TestTag("native.vocabulary.filters.actions"),
            new Box { Modifier.Weight(1f), Action(Localize("Common_Cancel"),
                "native.vocabulary.filters.cancel", vocabulary.CancelPhoneFilters, true, primary: false) },
            new Box { Modifier.Weight(1f), Action(Localize("Vocabulary_BulkApply"),
                "native.vocabulary.filters.apply", vocabulary.ApplyPhoneFilters, true) },
        });
        sheet.Add(content);
        return sheet;
    }

    /// <summary>The source filter selects, in source order, offering only values the catalog has.</summary>
    private List<ComposableNode> VocabularyFilterFields(VocabularyBrowser vocabulary,
        VocabularyBrowserList state, AndroidVisualPalette palette, bool live)
    {
        var words = state.Catalog.Words;
        var tags = words.Where(word => !string.IsNullOrWhiteSpace(word.Tags))
            .SelectMany(word => word.Tags!.Split(',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var lemmas = words.Select(word => word.Lemma)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var languages = words
            .Select(word => word.Language ?? word.AssociatedResources
                .FirstOrDefault(resource => !string.IsNullOrWhiteSpace(resource.Language))?.Language)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var fields = new List<ComposableNode>
        {
            VocabularyFilter(vocabulary, state, "association", "Vocabulary_Association",
                "Vocabulary_AllWords", ["associated", "orphaned"], live, palette,
                value => Localize(value == "associated" ? "Vocabulary_Associated" : "Vocabulary_Orphaned")),
            VocabularyFilter(vocabulary, state, "type", "NativeResources_TypeFilter",
                "Vocabulary_FilterTypeAll", ["word", "phrase", "sentence"], live, palette,
                value => Localize(value switch
                {
                    "word" => "Vocabulary_FilterTypeWord",
                    "phrase" => "Vocabulary_FilterTypePhrase",
                    _ => "Vocabulary_FilterTypeSentence"
                })),
            VocabularyFilter(vocabulary, state, "status", "Vocabulary_StatusLabel",
                "Vocabulary_AllStatus", ["known", "learning", "unknown", SearchQueryParser.StatusNotKnown], live, palette,
                value => Localize(value switch
                {
                    "known" => "Vocabulary_Known",
                    "learning" => "Vocabulary_Learning",
                    SearchQueryParser.StatusNotKnown => "Mountain_NotKnown",
                    _ => "Vocabulary_Unknown"
                })),
            VocabularyFilter(vocabulary, state, "source", "WordSource_Label", "WordSource_All",
                [.. WordSources.All, WordSources.Unsorted], live, palette, value => Localize(WordSources.TextKey(value))),
        };
        if (state.Catalog.Resources.Count > 0)
            fields.Add(VocabularyFilter(vocabulary, state, "resource", "Vocabulary_ResourceLabel",
                "Vocabulary_AllResources", state.Catalog.Resources.Select(resource => resource.Title)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), live, palette));
        if (tags.Length > 0)
            fields.Add(VocabularyFilter(vocabulary, state, "tag", "Vocabulary_TagLabel",
                "Vocabulary_AllTags", tags, live, palette));
        if (lemmas.Length > 0)
            fields.Add(VocabularyFilter(vocabulary, state, "lemma", "Vocabulary_LemmaLabel",
                "Vocabulary_AllLemmas", lemmas, live, palette));
        if (languages.Length > 0)
            fields.Add(VocabularyFilter(vocabulary, state, "language", "Vocabulary_LanguageLabel",
                "Vocabulary_AllLanguages", languages, live, palette));
        fields.Add(VocabularyFilter(vocabulary, state, "encoding", "Vocabulary_EncodingStrength",
            "Vocabulary_AllEncoding", ["strong", "good", "basic"], live, palette,
            value => Localize(value switch
            {
                "strong" => "Vocabulary_Strong",
                "good" => "Vocabulary_Good",
                _ => "Vocabulary_Basic"
            })));
        return fields;
    }

    private ComposableNode VocabularyFilter(VocabularyBrowser vocabulary, VocabularyBrowserList state,
        string type, string labelKey, string allKey, IReadOnlyList<string> values, bool live,
        AndroidVisualPalette palette, Func<string, string>? valueLabel = null)
    {
        var current = state.Filters.FilterValue(type, useDraft: !live);
        var known = values.Count;
        // A restored query can name a value the catalog no longer has; keep it selectable.
        if (!string.IsNullOrWhiteSpace(current)
            && !values.Any(value => value.Equals(current, StringComparison.OrdinalIgnoreCase)))
            values = [.. values, current];
        var options = new List<(string Value, string Label)> { (string.Empty, Localize(allKey)) };
        for (var index = 0; index < values.Count; index++)
            options.Add((values[index], index < known
                ? valueLabel?.Invoke(values[index]) ?? values[index] : values[index]));
        var selected = values.FirstOrDefault(value =>
            value.Equals(current, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        return MoreDropdown($"vocabulary.filter.{type}.{(live ? "live" : "sheet")}",
            $"native.vocabulary.filter.{type}", Localize(labelKey), options, selected,
            value => vocabulary.ChangeFilter(type, value.Length == 0 ? null : value, live),
            true, palette);
    }

    // ------------------------------------------------------------ Word editor

    /// <summary>A word's page; for Add Word (<see cref="NewWord"/>) the same form with what a new word has.</summary>
    private ComposableNode VocabularyWordPage(VocabularyBrowser vocabulary, AndroidVisualPalette palette)
    {
        var state = vocabulary.EditState;
        var adding = state.Creating;
        Action save = adding ? SaveNewWord : () => RunMoreOnUi(vocabulary.SaveAsync);
        Action leave = adding ? CloseNewWord : vocabulary.CloseWord;
        var saveLabel = Localize(adding ? "Common_Add" : "Common_Save");
        var header = ScreenHeader(Localize(adding ? "VocabWordEdit_AddTitle" : "VocabWordEdit_EditTitle"), palette, back: true,
            backAutomationId: "native.vocabulary.edit.back");
        if (state.Detail is not null && state.Draft is not null && header is TopAppBar bar)
            bar.Actions = VocabularyWordActions(vocabulary, state, palette);
        var rows = new List<VocabularyRow>();
        void Add(string key, Func<ComposableNode> content) => rows.Add(new(key, content));
        // What the page says stays above the fields: a row added over a scrolled list is out of sight.
        var notices = new List<ComposableNode>();
        if (state.Loading)
            notices.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.status"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize("Common_Loading"), palette, secondary: true),
            });
        var asksToLeave = adding && state.ErrorKey == VocabularyBrowser.SaveBeforeOpeningAnotherKey;
        if ((asksToLeave ? Localize("VocabWordEdit_NotAddedYet") : state.ErrorText(Localize)) is { } error)
            notices.Add(StatusAlert(error, palette, error: !asksToLeave,
                automationId: "native.vocabulary.edit.error"));
        // "Save or undo your changes": both actions under the message (as on iOS).
        if (state.ErrorKey == VocabularyBrowser.SaveBeforeOpeningAnotherKey
            && state is { Detail: not null, Draft: not null })
        {
            notices.Add(Action(saveLabel, "native.vocabulary.edit.unsaved.save", save, state.CanSave));
            notices.Add(Action(Localize("VocabWordEdit_DiscardChanges"),
                "native.vocabulary.edit.unsaved.discard", adding ? leave : vocabulary.DiscardEdits,
                !state.Saving && !state.Deleting, primary: false));
        }
        if (state.DeleteError is { } deleteError)
            notices.Add(StatusAlert(deleteError, palette, error: true,
                automationId: "native.vocabulary.edit.delete.error"));
        if (state.Detail is not { } detail || state.Draft is not { } draft)
        {
            if (!state.Loading)
                notices.Add(Action(Localize("Common_Retry"), "native.vocabulary.edit.retry",
                    () => RunMoreOnUi(vocabulary.RetryWordAsync), true, primary: false));
            notices.Add(Action(Localize("Common_Cancel"), "native.vocabulary.edit.cancel",
                leave, true, primary: false));
            return VocabularyWordColumn(header, notices, rows);
        }
        var editable = !state.Saving;
        if (state.Saving)
            notices.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.saving"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(saveLabel, palette, secondary: true),
            });

        Add("terms", () =>
        {
            var terms = new List<ComposableNode>
            {
                VocabularyTermsHeading(vocabulary, state, palette),
                VocabularyTargetField(vocabulary, state, draft, palette),
                WordField(vocabulary, "VocabWordEdit_NativeLanguageTerm", "VocabWordEdit_NativePlaceholder",
                    "native.vocabulary.edit.native", draft.NativeTerm, nameof(draft.NativeTerm),
                    editable, palette),
            };
            if (!adding)
            {
                terms.Add(VocabularySourceRow(detail.Word, palette));
                terms.AddRange(VocabularyTranslationCheckRows(vocabulary, state, palette));
            }
            return Card(palette, "native.vocabulary.edit.terms", terms.ToArray());
        });
        Add("encoding", () => VocabularyEncodingCard(vocabulary, state, detail, draft,
            editable, palette));
        // Source: Reference Sentences for an existing word; a new one has none yet.
        if (!adding)
            Add("examples", () => VocabularyExamplesCard(vocabulary, state, palette));
        if (draft.LexicalUnitType is LexicalUnitType.Phrase or LexicalUnitType.Sentence
            || detail.HasConstituentLinks)
            Add("constituents", () =>
            {
                var items = new List<ComposableNode>
                {
                    WordSectionHeading("NativeVocabulary_Constituents", palette),
                };
                if (detail.HasConstituentLinks)
                    items.Add(Caption(Localize("NativeVocabulary_ConstituentsLocked"), palette,
                        "native.vocabulary.edit.constituents.warning"));
                if (detail.Constituents.Count == 0)
                    items.Add(Body(Localize("NativeVocabulary_NoConstituents"), palette, secondary: true));
                foreach (var constituent in detail.Constituents)
                    items.Add(Body($"{constituent.TargetTerm} · {constituent.NativeTerm}", palette,
                        modifier: Modifier.TestTag($"native.vocabulary.edit.constituent.{constituent.Id}")));
                return Card(palette, "native.vocabulary.edit.constituents", items.ToArray());
            });
        // History: a heading row, then one lazy row per learning event.
        if (!adding)
        {
            Add("progress", () => VocabularyProgressCard(vocabulary, state, detail, palette));
            Add("history", () => VocabularyHistoryHeading(detail, palette));
        }
        foreach (var item in detail.History)
        {
            var entry = item;
            Add($"history.{entry.Id}", () => VocabularyHistoryRow(entry, palette));
        }
        Add("resources", () => VocabularyResourcesCard(vocabulary, detail, draft,
            editable, palette));
        // The More menu's Delete is disabled for a word the server would keep; this says why.
        if (VocabularyWordCommands.DeleteBlockedReason(detail, Localize) is { } deleteBlocked)
            Add("delete.blocked", () => Caption(deleteBlocked, palette,
                "native.vocabulary.edit.delete.blocked"));
        var page = VocabularyWordColumn(header, notices, rows);
        if (vocabulary.IsDeleteConfirmationPresented)
            page.Add(VocabularyDeleteDialog(vocabulary, state, detail, palette));
        return page;
    }

    private static Column VocabularyWordColumn(ComposableNode header, List<ComposableNode> notices, List<VocabularyRow> rows)
    {
        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.vocabulary.edit.page"),
            header,
        };
        if (notices.Count > 0)
        {
            var above = new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxWidth().Padding(start: AndroidVisualTheme.PagePadding, end: AndroidVisualTheme.PagePadding, bottom: 12),
            };
            foreach (var notice in notices)
                above.Add(notice);
            page.Add(above);
        }
        page.Add(new LazyColumn<VocabularyRow>(rows, row => row.Content())
        {
            Key = row => row.Key,
            Modifier = Modifier.FillMaxWidth().Weight(1f)
                .Padding(horizontal: AndroidVisualTheme.PagePadding)
                .TestTag("native.vocabulary.edit.scroll"),
            VerticalArrangement = Arrangement.SpacedBy(12),
        });
        return page;
    }

    private static ComposableNode WordSectionHeading(string key, AndroidVisualPalette palette) =>
        Heading(Localize(key), palette, 20, Modifier.TestTag($"native.vocabulary.edit.section.{key}")
            .Semantics(semantics => semantics.Heading()));

    private ComposableNode WordField(VocabularyBrowser vocabulary, string labelKey, string placeholderKey,
        string tag, string value, string property, bool editable,
        AndroidVisualPalette palette, int lines = 1)
    {
        var label = Localize(labelKey);
        return new OutlinedTextField(value, text =>
        {
            vocabulary.ChangeDraft(property, text);
            RenderMoreNow();
        }, enabled: editable, singleLine: lines == 1, minLines: lines)
        {
            Modifier = Modifier.FillMaxWidth().TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription(label)),
            Label = new Text(label),
            Placeholder = new Text(Localize(placeholderKey)),
        };
    }

    private ComposableNode VocabularyTargetField(VocabularyBrowser vocabulary, VocabularyBrowserEdit state,
        NativeVocabularyEditDraft draft, AndroidVisualPalette palette)
    {
        var label = Localize("VocabWordEdit_PlayAudio");
        var play = new IconButton(() => RunMoreOnUi(vocabulary.PlayAudioAsync),
            enabled: !state.PlayingAudio && !state.Saving && !string.IsNullOrWhiteSpace(draft.TargetTerm))
        {
            Modifier = Modifier.TestTag("native.vocabulary.edit.audio")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        play.Add(new Icon(Icons.Default.PlayArrow, label)
        {
            Modifier = Modifier.Size(26),
            Tint = state.PlayingAudio ? palette.PrimaryText : palette.Text,
        });
        var field = new OutlinedTextField(draft.TargetTerm, text =>
        {
            vocabulary.ChangeDraft(nameof(draft.TargetTerm), text);
            RenderMoreNow();
        }, enabled: !state.Saving, singleLine: true)
        {
            Modifier = Modifier.Weight(1f).TestTag("native.vocabulary.edit.target")
                .Semantics(semantics => semantics.ContentDescription(
                    Localize("VocabWordEdit_TargetLanguageTerm"))),
            Label = new Text(Localize("VocabWordEdit_TargetLanguageTerm")),
            Placeholder = new Text(Localize("VocabWordEdit_TargetPlaceholder")),
        };
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.target.field"),
            field,
            play,
        };
    }

    private ComposableNode VocabularyEncodingCard(VocabularyBrowser vocabulary, VocabularyBrowserEdit state,
        NativeVocabularyDetail detail, NativeVocabularyEditDraft draft, bool editable,
        AndroidVisualPalette palette)
    {
        var items = new List<ComposableNode>
        {
            WordSectionHeading("VocabWordEdit_EncodingMemoryAids", palette),
            WordField(vocabulary, "VocabWordEdit_Lemma", "VocabWordEdit_LemmaPlaceholder",
                "native.vocabulary.edit.lemma", draft.Lemma ?? string.Empty, nameof(draft.Lemma),
                editable, palette),
        };
        if (!state.Creating)
            items.Insert(1, Body($"{Localize("VocabWordEdit_EncodingStrength")} {Localize(EncodingKey(detail.Word.EncodingLabel))}",
                palette, modifier: Modifier.TestTag("native.vocabulary.edit.encoding")));
        var languages = new[] { string.Empty }.Concat(Constants.Languages)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var selectedLanguage = languages.FirstOrDefault(value =>
            value.Equals(draft.Language ?? string.Empty, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        items.Add(MoreDropdown("vocabulary.edit.language", "native.vocabulary.edit.language",
            Localize("VocabWordEdit_Language"),
            languages.Select(value => (value, value.Length == 0 ? Localize("VocabWordEdit_NotSet") : value))
                .ToArray(),
            selectedLanguage, value =>
            {
                vocabulary.ChangeDraft(nameof(draft.Language), value);
                RenderMoreNow();
            }, editable, palette));
        var types = draft.LexicalUnitType is LexicalUnitType.Unknown or LexicalUnitType.Idiom
            ? new[] { draft.LexicalUnitType, LexicalUnitType.Word, LexicalUnitType.Phrase, LexicalUnitType.Sentence }
            : new[] { LexicalUnitType.Word, LexicalUnitType.Phrase, LexicalUnitType.Sentence };
        items.Add(MoreDropdown("vocabulary.edit.type", "native.vocabulary.edit.type",
            Localize("NativeResources_TypeFilter"),
            types.Select(value => (value.ToString(), Localize(value switch
            {
                LexicalUnitType.Phrase => "Vocabulary_FilterTypePhrase",
                LexicalUnitType.Sentence => "Vocabulary_FilterTypeSentence",
                LexicalUnitType.Unknown => "VocabWordEdit_Unknown",
                LexicalUnitType.Idiom => "NativeResources_LexicalIdiom",
                _ => "Vocabulary_FilterTypeWord"
            }))).ToArray(),
            draft.LexicalUnitType.ToString(), value =>
            {
                vocabulary.ChangeDraft(nameof(draft.LexicalUnitType), value);
                RenderMoreNow();
            }, editable && !detail.HasConstituentLinks, palette));
        items.Add(WordField(vocabulary, "VocabWordEdit_Tags", "VocabWordEdit_TagsPlaceholder",
            "native.vocabulary.edit.tags", draft.Tags ?? string.Empty, nameof(draft.Tags),
            editable, palette));
        items.Add(WordField(vocabulary, "VocabWordEdit_MnemonicStory", "VocabWordEdit_MnemonicStory",
            "native.vocabulary.edit.mnemonic", draft.MnemonicText ?? string.Empty, nameof(draft.MnemonicText),
            editable, palette, lines: 4));
        items.Add(WordField(vocabulary, "VocabWordEdit_MnemonicImageUrl", "VocabWordEdit_MnemonicImageUrl",
            "native.vocabulary.edit.image.url", draft.MnemonicImageUri ?? string.Empty,
            nameof(draft.MnemonicImageUri), editable, palette));
        if (state.Photo is { } photo && VocabularyPhotoPainter(photo.Bytes) is { } painter)
            items.Add(new Image(painter, Localize("VocabWordEdit_MnemonicAlt"))
            {
                Modifier = Modifier.FillMaxWidth().Height(120)
                    .TestTag("native.vocabulary.edit.image.preview"),
                ContentScale = ContentScale.Fit,
            });
        return Card(palette, "native.vocabulary.edit.memory", items.ToArray());
    }

    private Painter? VocabularyPhotoPainter(byte[] bytes)
    {
        if (!ReferenceEquals(_vocabularyPhoto.Source, bytes))
        {
            _vocabularyPhoto.Bitmap?.Dispose();
            _vocabularyPhoto = (bytes, DecodeSampled(bytes, 1024));
        }
        if (_vocabularyPhoto.Bitmap is not { } bitmap)
            return null;
        return BitmapPainterKt.BitmapPainter(
            image: AndroidImageBitmap_androidKt.AsImageBitmap(bitmap), srcOffset: 0L,
            srcSize: ((long)bitmap.Width << 32) | (uint)bitmap.Height, filterQuality: 1);
    }

    private ComposableNode VocabularyProgressCard(VocabularyBrowser vocabulary, VocabularyBrowserEdit state,
        NativeVocabularyDetail detail, AndroidVisualPalette palette)
    {
        var progress = detail.Progress;
        var status = Localize(detail.Word.IsKnown ? "VocabWordEdit_Known" : detail.Word.Status switch
        {
            LearningStatus.Known => "VocabWordEdit_Known",
            LearningStatus.Learning => "VocabWordEdit_Learning",
            _ => "VocabWordEdit_Unknown"
        });
        // NextReviewDate is a UTC instant; "due now / tomorrow" is the learner's local day.
        var today = DateTime.Now.Date;
        var next = progress?.NextReviewDate?.ToLocalTime() is not { } review
            ? Localize("VocabWordEdit_NotScheduled")
            : review.Date <= today
                ? Localize("VocabWordEdit_DueNow")
                : review.Date == today.AddDays(1)
                    ? Localize("VocabWordEdit_Tomorrow")
                    : review.Date <= today.AddDays(7)
                        ? string.Format(CultureInfo.CurrentCulture, Localize("VocabWordEdit_DaysAway"),
                            (review.Date - today).Days)
                        : review.ToString("MMM d", CultureInfo.CurrentCulture);
        var summary = progress is null
            ? Localize("VocabWordEdit_StartPracticing")
            : string.Join("\n",
                $"{Localize("NativeVocabQuiz_Details_CurrentStreak")}: "
                    + progress.CurrentStreak.ToString("F1", CultureInfo.CurrentCulture),
                $"{Localize("NativeVocabQuiz_Details_ProductionInStreak")}: {progress.ProductionInStreak}/2",
                $"{Localize("NativeVocabQuiz_Details_MasteryScore")}: "
                    + progress.MasteryScore.ToString("P0", CultureInfo.CurrentCulture));
        ComposableNode Value(string key, string value, string tag) => new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().TestTag($"{tag}.row"),
            Caption(Localize(key), palette),
            Body(value, palette, modifier: Modifier.TestTag(tag)),
        };
        var items = new List<ComposableNode>
        {
            WordSectionHeading("VocabWordEdit_LearningProgress", palette),
            // docs/known-words-plan.md: the status and, for a Known word, who decided it.
            Value("VocabWordEdit_Status", detail.KnownSource switch
                {
                    VocabularyKnownSource.Learner => $"{status} · {Localize("VocabWordEdit_KnownMarked")}",
                    VocabularyKnownSource.Practice => $"{status} · {Localize("VocabWordEdit_EarnedThrough")}",
                    _ => status
                },
                "native.vocabulary.edit.progress.status"),
            Value("VocabWordEdit_Details", summary, "native.vocabulary.edit.progress.details"),
            Value("VocabWordEdit_NextReview", next, "native.vocabulary.edit.progress.review"),
        };
        // Source status buttons: Practice Again for a Known word, Mark Known otherwise (in
        // Learner-led only), and Start Over once the word has practice or a status.
        void Mark(VocabularyLearnerAction action, string tag) =>
            items.Add(Action(Localize(VocabularyBrowser.ActionKey(action)), tag,
                () => RunMoreOnUi(() => vocabulary.MarkOpenWordAsync(action)), state.CanMark,
                primary: false));
        if (detail.CanPracticeAgain)
            Mark(VocabularyLearnerAction.PracticeAgain, "native.vocabulary.edit.practice-again");
        else if (detail.CanMarkKnown)
            Mark(VocabularyLearnerAction.MarkKnown, "native.vocabulary.edit.mark-known");
        if (detail.CanStartOver)
            Mark(VocabularyLearnerAction.StartOver, "native.vocabulary.edit.start-over");
        if (state.Marking)
            items.Add(new LinearProgressIndicator
            {
                TrackColor = palette.Track,
                Modifier = Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.marking"),
            });
        return Card(palette, "native.vocabulary.edit.progress", items.ToArray());
    }

    private const string VocabularySelectMenuKey = "vocabulary.select.status";
    private const string VocabularySelectLanguageMenuKey = "vocabulary.select.language";

    /// <summary>Select mode's bar actions: the status menu, Select All and Done.</summary>
    private ComposableNode VocabularySelectActions(VocabularyBrowser vocabulary,
        VocabularyBrowserList state, AndroidVisualPalette palette)
    {
        var status = new TextButton(() => ToggleMoreMenu(VocabularySelectMenuKey),
            enabled: state.CanMarkSelected)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag("native.vocabulary.select.actions"),
        };
        status.Add(new Text(Localize("NativeVocabulary_BulkActions")));
        var menu = PopupMenu(expanded: _moreMenu == VocabularySelectMenuKey,
            onDismissRequest: CloseMoreMenu);
        void Mark(VocabularyLearnerAction action, string tag) =>
            menu.Add(VocabularyMenuItem(Localize(VocabularyBrowser.ActionKey(action)), tag,
                state.CanMarkSelected, () => RunMoreOnUi(() => vocabulary.RequestMarkSelectedAsync(action))));
        if (state.OffersMarkKnown)
            Mark(VocabularyLearnerAction.MarkKnown, "native.vocabulary.select.mark-known");
        Mark(VocabularyLearnerAction.PracticeAgain, "native.vocabulary.select.practice-again");
        Mark(VocabularyLearnerAction.StartOver, "native.vocabulary.select.start-over");
        // Source bulk edit: Set Language (its own menu), Add Tags and Delete.
        menu.Add(new HorizontalDivider { Color = palette.Border });
        menu.Add(VocabularyMenuItem(Localize("Vocabulary_BulkActionSetLanguage"),
            "native.vocabulary.select.language", state.CanMarkSelected,
            () => ToggleMoreMenu(VocabularySelectLanguageMenuKey)));
        menu.Add(VocabularyMenuItem(Localize("Vocabulary_BulkActionAddTags"),
            "native.vocabulary.select.tags", state.CanMarkSelected, vocabulary.OpenTagEntry));
        menu.Add(new HorizontalDivider { Color = palette.Border });
        menu.Add(VocabularyMenuItem(Localize("Vocabulary_BulkActionDelete"),
            "native.vocabulary.select.delete", state.CanMarkSelected, vocabulary.RequestBulkDelete,
            state.CanMarkSelected ? palette.Danger : null));
        var languages = PopupMenu(expanded: _moreMenu == VocabularySelectLanguageMenuKey,
            onDismissRequest: CloseMoreMenu);
        foreach (var language in Constants.Languages)
        {
            var chosen = language;
            languages.Add(VocabularyMenuItem(chosen, $"native.vocabulary.select.language.{chosen}",
                state.CanMarkSelected, () => RunMoreOnUi(() => vocabulary.SetSelectedLanguageAsync(chosen))));
        }
        var all = new TextButton(vocabulary.SelectAllFiltered, enabled: !state.Marking)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag("native.vocabulary.select.all"),
        };
        all.Add(new Text(Localize("Vocabulary_SelectAll")));
        var done = new TextButton(() => vocabulary.SetSelecting(false), enabled: !state.Marking)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag("native.vocabulary.select.done"),
        };
        done.Add(new Text(Localize("Common_Done")));
        return new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
        {
            new Box { status, menu, languages },
            all,
            done,
        };
    }

    private ComposableNode VocabularyHistoryHeading(NativeVocabularyDetail detail, AndroidVisualPalette palette)
    {
        var column = new Column(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.history"),
            WordSectionHeading("VocabWordEdit_HistoryTitle", palette),
        };
        if (detail.History.Count == 0)
            column.Add(Body(Localize("VocabWordEdit_HistoryEmpty"), palette, secondary: true,
                modifier: Modifier.TestTag("native.vocabulary.edit.history.empty")));
        else
        {
            var attempts = detail.History.Count(item => !item.IsPassive);
            column.Add(Caption(string.Format(CultureInfo.CurrentCulture,
                    Localize("VocabWordEdit_HistorySummary"), attempts, detail.History.Count - attempts),
                palette, "native.vocabulary.edit.history.count"));
        }
        return column;
    }

    private ComposableNode VocabularyHistoryRow(NativeVocabularyHistory item, AndroidVisualPalette palette) =>
        Body($"{Localize(item.IsPassive ? "VocabWordEdit_HistoryExposure"
                : item.WasCorrect ? "VocabWordEdit_HistoryCorrect" : "VocabWordEdit_HistoryIncorrect")} · "
            + $"{(item.Activity.Length == 0 ? Localize("VocabWordEdit_HistoryPractice") : item.Activity)} "
            + $"· {item.LearnedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
            + (string.IsNullOrWhiteSpace(item.ResourceTitle) ? string.Empty : $" · {item.ResourceTitle}"),
            palette, secondary: item.IsPassive,
            modifier: Modifier.TestTag($"native.vocabulary.edit.history.{item.Id}"));

    /// <summary>
    /// As on iOS: the word's own resources only, each with Remove, and Add to
    /// Resource listing the others. A smart resource fills itself: shown, never removed or
    /// offered. Changes wait for Save.
    /// </summary>
    private ComposableNode VocabularyResourcesCard(VocabularyBrowser vocabulary, NativeVocabularyDetail detail,
        NativeVocabularyEditDraft draft, bool editable, AndroidVisualPalette palette)
    {
        var state = vocabulary.EditState;
        var selected = state.SelectedResources;
        var items = new List<ComposableNode>
        {
            WordSectionHeading("VocabWordEdit_ResourceAssociations", palette),
            Body(string.Format(CultureInfo.CurrentCulture, Localize("VocabWordEdit_SelectedCount"),
                selected.Count), palette, secondary: true,
                modifier: Modifier.TestTag("native.vocabulary.edit.resources.count")),
        };
        if (detail.AvailableResources.Count == 0)
            items.Add(Body(Localize("VocabWordEdit_NoResources"), palette, secondary: true,
                modifier: Modifier.TestTag("native.vocabulary.edit.resources.none")));
        if (state.ResourceNote(Localize) is { } note)
            items.Add(Body(note, palette, secondary: true,
                modifier: Modifier.TestTag("native.vocabulary.edit.resources.empty")));
        foreach (var resource in selected)
        {
            var id = resource.Id;
            var row = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag($"native.vocabulary.edit.resource.{id}"),
                Body(resource.Title, palette, modifier: Modifier.Weight(1f)),
            };
            if (resource.IsSmartResource)
                row.Add(Caption(Localize("SmartResource"), palette));
            else
            {
                var label = string.Format(CultureInfo.CurrentCulture,
                    Localize("VocabWordEdit_RemoveFromResource"), resource.Title);
                var remove = new IconButton(() => vocabulary.ToggleResource(id, false), enabled: editable)
                {
                    Modifier = Modifier.TestTag($"native.vocabulary.edit.resource.{id}.remove")
                        .Semantics(semantics => semantics.ContentDescription(label)),
                };
                remove.Add(new Icon(Icons.Default.Close, label)
                {
                    Modifier = Modifier.Size(22),
                    Tint = palette.Text,
                });
                row.Add(remove);
            }
            items.Add(row);
        }
        var addable = state.AddableResources;
        if (addable.Count > 0)
        {
            const string key = "vocabulary.edit.resources.add";
            var label = Localize("VocabWordEdit_AddToResource");
            var add = new TextButton(() => ToggleMoreMenu(key), enabled: editable)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag("native.vocabulary.edit.resources.add")
                    .Semantics(semantics => semantics.ContentDescription(label)),
            };
            add.Add(new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                // An icon needs its tint here (no content colour reaches it in this shell).
                new Icon(Icons.Default.Add, null) { Modifier = Modifier.Size(20), Tint = palette.PrimaryText },
                new Text(label),
            });
            var menu = PopupMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu);
            foreach (var resource in addable)
            {
                var id = resource.Id;
                menu.Add(VocabularyMenuItem(resource.Title,
                    $"native.vocabulary.edit.resources.add.{id}", editable,
                    () => vocabulary.ToggleResource(id, true)));
            }
            items.Add(new Box { add, menu });
        }
        return Card(palette, "native.vocabulary.edit.resources", items.ToArray());
    }
}
