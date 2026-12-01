using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SentenceStudio.Native.iOS.App;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeVocabularyRouteTests
{
    [Fact]
    public void WordEditorPopsOnlyAfterSaveOrCancelOnItsVocabularyStack()
    {
        string[] mounted = [
            ApplicationFormRoutes.Vocabulary,
            ApplicationFormRoutes.VocabularyWordForm
        ];
        Assert.False(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: true, formMounted: true, canNavigateBack: true,
            path: mounted));
        Assert.True(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: false, formMounted: true, canNavigateBack: true,
            path: mounted));
        Assert.False(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: false, formMounted: true, canNavigateBack: false,
            path: mounted));
        Assert.False(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: false, formMounted: true, canNavigateBack: true,
            path: [ApplicationFormRoutes.Skills, ApplicationFormRoutes.SkillForm]));
        // Captain 2026-11-14: the duplicate page's Edit opens the editor above that page.
        string[] aboveDuplicates = [
            ApplicationFormRoutes.Vocabulary,
            ApplicationFormRoutes.VocabularyDuplicates,
            ApplicationFormRoutes.VocabularyWordForm
        ];
        Assert.True(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: false, formMounted: true, canNavigateBack: true,
            path: aboveDuplicates));
        Assert.False(ApplicationFormRoutes.ShouldPopVocabularyWordForm(
            formOpen: false, formMounted: true, canNavigateBack: true,
            path: [ApplicationFormRoutes.Vocabulary, ApplicationFormRoutes.VocabularyDuplicates]));
    }

    [Fact]
    public void DelayedCatalogCompletion_ReprojectsMountedPhoneChoicesWithoutResettingDraft()
    {
        // The shared browser reloads; the iOS coordinator turns Sheet into the sheet version.
        var browser = Flat(SharedSource("Features/Vocabulary/VocabularyBrowser.cs"));
        var reload = SourceSlice.Between(browser,
            "internal async Task ReloadAsync()",
            // OpenWordAsync says whether the word opened since 2026-11-17 (Sam's word lists).
            "internal async Task<bool> OpenWordAsync(");
        Assert.Contains("_catalog = catalog;", reload);
        var completion = SourceSlice.From(reload, "finally");
        Assert.Contains("VocabularyChanges.List | (_filters?.PhoneSheetOpen == true", completion);
        Assert.Contains("? VocabularyChanges.Sheet", completion);
        Assert.DoesNotContain("OpenPhoneSheet()", completion);
        Assert.DoesNotContain("ApplyPhoneSheet()", completion);
        Assert.Contains("var sheet = (changes & VocabularyChanges.Sheet) != 0;",
            Flat(Source("Features/Vocabulary/VocabularyCoordinator.cs")));

        var scene = Source("App/ApplicationScene.Vocabulary.cs");
        Assert.Contains("_renderedVocabularySheetVersion != _app.VocabularySheetVersion",
            scene);
        Assert.Contains(
            "Replace(_vocabularyFilterSlot, _app.RenderVocabularyFilters(_style));",
            scene);
        Assert.Contains(
            "_vocabularySheet.IsPresented = _app.IsVocabularyFilterPresented;",
            scene);
        var view = Source("Features/Vocabulary/VocabularyListView.cs");
        Assert.Contains("FilterFields(state, style, text, actions.Change, useDraft: true);", view);
        Assert.Contains("var words = state.Catalog.Words;", view);
        Assert.Contains("var resources = state.Catalog.Resources;", view);
        // The filter column, the phone sheet and the filter menu share one list of choices.
        Assert.Contains("FilterChoices(state, text).Select(choice =>", view);
        Assert.Contains(": Filter(choice.Type, choice.LabelKey,", view);
        Assert.Contains("foreach (var filter in FilterChoices(state, text))", view);
        foreach (var type in new[] { "resource", "tag", "lemma", "language" })
            Assert.Contains($"choices.Add(new(\"{type}\"", view);
    }

    [Fact]
    public void VocabularyListRefresh_MutatesMountedRegionsButNotToolbarOrSearch()
    {
        var browser = Source("Features/Vocabulary/VocabularyListView.cs");
        Assert.Contains("ToolbarActions(state, text, actions, wide, ready))", browser);
        // A mounted toolbar button keeps its action, so the grid/list switch reads the mode
        // when tapped (Captain 2026-11-09).
        Assert.Contains("BrowserPage.ViewToggle(Prefix, state.ListMode, actions.ToggleListMode,", browser);
        // Captain 2026-11-10: Add (+) last, the same plain icon as every browse page.
        Assert.Contains("shown.Add(BrowserPage.AddButton(Prefix, text(\"Vocabulary_Add\"), addWord,", browser);
        Assert.Contains("AddWord: AddWord,", Source("Features/Vocabulary/VocabularyCoordinator.cs"));
        // The bottom bar's field holds the words beside the filter chips (Captain 2026-11-12).
        Assert.Contains("SearchField: SearchField,", Source("Features/Vocabulary/VocabularyCoordinator.cs"));
        var coordinator = Source("Features/Vocabulary/VocabularyCoordinator.cs");
        Assert.Contains("ToggleListMode: () => SetListMode(!ListMode),", coordinator);

        var scene = Source("App/ApplicationScene.Vocabulary.cs");
        var refresh = SourceSlice.Between(scene,
            "private void UpdateVocabularyList(",
            "private void UpdateVocabularyWord(");
        Assert.Contains("var current = _vocabularySlot.Children.Single();", refresh);
        Assert.Contains("!BrowserPageUpdate.Vocabulary.TryUpdateInPlace(current, next)", refresh);
        Assert.DoesNotContain("current.RemoveAt(", refresh);
        Assert.DoesNotContain("current.Add(", refresh);
        Assert.Contains("next.Dispose();", refresh);

        var update = Source("Features/Browse/BrowserPageUpdate.cs");
        Assert.Contains("if (current.Kind != \"toolbar\")", update);
        Assert.Contains("if (mounted.Shape != fresh.Shape)", update);
        Assert.Contains("Vocabulary = new(\"native.vocabulary\", headerKeep: 1);", update);
        Assert.Contains("($\"{prefix}.search.row\", 1),", update);
        // The search bar sits below the scroll (Captain 2026-11-12), so the content keeps no rows.
        Assert.Contains("($\"{prefix}.scroll.content\", 0),", update);
        Assert.Contains("($\"{prefix}.results.header\", headerKeep),", update);
        Assert.Contains("($\"{prefix}.results.content\", LeadingHeader),", update);
        // Another sort or grid/list choice mounts a new page, so the results start at the top.
        Assert.Contains("|| arrangement != _renderedVocabularyArrangement);", scene);
        Assert.Contains("child.SystemImageName = nextChild.SystemImageName;", update);
        Assert.Contains("button.WithAccessibilitySelected(next.AccessibilitySelected);", update);
    }

    [Fact]
    public void VocabularyFilterAndEditor_KeepNonContainerViewsInsideMutableHosts()
    {
        var scene = Source("App/ApplicationScene.Vocabulary.cs");
        Assert.Contains("_vocabularySlot = Views.VStack(_app.RenderVocabularyList(_style))",
            scene);
        Assert.Contains("_vocabularyFilterSlot = Views.VStack(", scene);
        Assert.Contains("_vocabularySheet = Views.Sheet(_vocabularySlot,", scene);
        Assert.Contains(
            "Replace(_vocabularyFilterSlot, _app.RenderVocabularyFilters(_style));",
            scene);
        Assert.Contains(
            "_vocabularySheet.IsPresented = _app.IsVocabularyFilterPresented;",
            scene);
        Assert.Contains("_vocabularyWordSlot = Views.VStack(", scene);
        // The editor page sits in its own host, inside the delete confirmation once the word
        // has loaded, so a re-render never replaces the presenting confirmation.
        Assert.Contains(
            "Replace(_vocabularyWordContent, _app.RenderVocabularyWord(_style));",
            scene);
        Assert.Contains("Replace(_vocabularyWordSlot, confirmation);", scene);
        // The system confirmation dialog (Captain 2026-11-13): shown while the request waits,
        // gone once Delete is running.
        Assert.Contains(
            "var asking = _app.IsVocabularyDeletePresented && !_app.IsVocabularyDeletePending;",
            scene);
        Assert.Contains("_vocabularyDeleteConfirmation.IsPresented = asking;", scene);
        Assert.DoesNotContain("_vocabularyWordContent.RemoveAt(", scene);
        Assert.Contains("FindFocusedInput(_vocabularyWordSlot)", scene);
        Assert.Contains("input.FocusRequested = true;", scene);
        Assert.DoesNotContain("_vocabularySheet.RemoveAt(", scene);
        Assert.DoesNotContain("_vocabularyWordSlot.RemoveAt(", scene);
        Assert.DoesNotContain("_vocabularyFilterSlot.RemoveAt(", scene);

        var editor = Source("Features/Vocabulary/VocabularyWordEditView.cs");
        // A load error is a notices Section with Retry and Cancel rows.
        Assert.Contains("return PageContent([Views.Section(string.Empty, notices.ToArray())], style);",
            editor);
        // Captain 2026-11-10: one plain Save as the toolbar's last (primary) action at every
        // width; nothing under the last card. Captain 2026-11-13 (the native form pattern):
        // Delete is a trash icon beside Save and Find Duplicates a row of the terms Section, so
        // there is no More menu. A new word's form says Add and has neither (source add mode).
        Assert.Contains("return Views.Toolbar(PageContent(fields, style), delete, save)", editor);
        Assert.Contains("Views.Button(Views.Label(text(\"Common_Delete\"), \"trash\")", editor);
        Assert.Contains("native.vocabulary.edit.duplicates", editor);
        Assert.Contains("var saveKey = creating ? \"Common_Add\" : \"Common_Save\";", editor);
        Assert.Contains("var save = Views.Button(text(saveKey), actions.Save)", editor);
        Assert.Contains("return Views.Toolbar(PageContent(fields, style), save)", editor);
        Assert.DoesNotContain("Views.Menu(text(\"More\")", editor);
        Assert.DoesNotContain("PrimaryButton(text(\"Common_Save\")", editor);
        Assert.DoesNotContain("native.vocabulary.edit.actions", editor);
        Assert.DoesNotContain("ViewportWidth >= 768", editor);
        // The toolbar Save follows typing (one enable rule), as a plain button.
        Assert.Contains("actions.RegisterSave(save);", editor);
        var coordinator = Source("Features/Vocabulary/VocabularyCoordinator.cs");
        Assert.Contains("RegisterSave: view => _saveButtons.Add(view),", coordinator);
        Assert.Contains("button.IsEnabled = enabled;", coordinator);
        Assert.Contains("NativeForm.Page(style, sections,", editor);
        // A resource or sentence change refills only its card, so the page keeps its scroll,
        // on the next main-queue turn (not inside the tap of the button it replaces).
        Assert.Contains("ScheduleRefill(VocabularyEditSection.Resources);", coordinator);
        Assert.Contains("ScheduleRefill(VocabularyEditSection.Examples);", coordinator);
        Assert.Contains("DispatchQueue.MainQueue.DispatchAsync(() =>", coordinator);
        Assert.Contains("whole |= !RefillSection(pending);", coordinator);
        Assert.Contains("slot.RemoveAt(0);", coordinator);
    }

    // Review 2026-11-05: one Vocabulary browser for both heads. The iOS coordinator derives
    // from it and keeps the SwiftUI bindings; every store call in it goes off the main thread.
    // Checked with whitespace collapsed, so formatting does not matter.
    [Fact]
    public void Coordinator_IsTheSharedBrowserWithStoreWorkOffTheMainThread()
    {
        var coordinator = Flat(Source("Features/Vocabulary/VocabularyCoordinator.cs"));
        Assert.Contains("class VocabularyCoordinator : VocabularyBrowser", coordinator);
        foreach (var store in new[] { "_store.", "IVocabularyCleanupHost", "VocabularyWordCleanup(",
                     "VocabularyDuplicateFinder(", "TryOwner(" })
            Assert.DoesNotContain(store, coordinator);
        Assert.Contains("protected override async Task<T> OffUiAsync<T>(Func<Task<T>> work)", coordinator);
        Assert.Contains("await Task.Run(work).ConfigureAwait(false);", coordinator);
        Assert.Contains("await new MainQueue();", coordinator);

        var browser = Flat(SharedSource("Features/Vocabulary/VocabularyBrowser.cs"));
        var storeCalls = Regex.Matches(browser, @"_store\.").Count;
        Assert.True(storeCalls > 0);
        Assert.Equal(storeCalls, Regex.Matches(browser, @"OffUiAsync\(\(\) => _store\.").Count);
        // Reference Sentences: each write is a store call the one writer runs off the UI thread.
        var examples = Flat(SharedSource("Features/Vocabulary/VocabularyBrowser.Examples.cs"));
        var exampleCalls = Regex.Matches(examples, @"_store\.").Count;
        Assert.Equal(7, exampleCalls);
        Assert.Equal(exampleCalls,
            Regex.Matches(examples, @"\(owner, wordId\) => _store\.").Count
            + Regex.Matches(examples, @"OffUiAsync\(\(\) => _store\.").Count);
        Assert.Contains("result = await OffUiAsync(() => write(owner, wordId));", examples);

        // One Card overload, rows only: a SwiftView? header parameter would capture a card's
        // first row (the SwiftUIViews harness builds the cards to prove it).
        var editor = Flat(Source("Features/Vocabulary/VocabularyWordEditView.cs"));
        Assert.Single(Regex.Matches(editor, @"static SwiftView Card\("));
        Assert.Contains("private static SwiftView Card( SourceUiStyle style, string titleKey, "
            + "Func<string, string> text, params SwiftView[] content)", editor);
        // The Vocabulary Terms card has built its own Section since Check Translation (issue
        // 495): Find Duplicates and the check are rows after the terms, not a header action.
        Assert.Contains("return Views.Section(text(\"VocabWordEdit_VocabularyTerms\"), "
            + "rows.ToArray());", editor);
    }

    private static string Flat(string source) => Regex.Replace(source, @"\s+", " ");

    private static string SharedSource(string relativePath) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native", relativePath)));

    private static string Source(string relativePath) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", relativePath)));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
