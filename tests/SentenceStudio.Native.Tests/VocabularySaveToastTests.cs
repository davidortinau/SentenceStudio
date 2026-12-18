using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 846: a saved word is confirmed by a toast, not a line above the list, and beside the
/// list (the iPad split view) the editor stays open on the saved word.
/// </summary>
public sealed class VocabularySaveToastTests
{
    [Fact]
    public async Task Save_ConfirmsWithAToastAndWritesNothingAboveTheList()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(NativeSliceFixture.UserA));
        var wordId = fixture.WordId(NativeSliceFixture.UserA, 0);
        Assert.True(await browser.OpenWordAsync(wordId));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "edited meaning");

        await browser.SaveAsync();

        var list = browser.ListState;
        Assert.Null(list.Feedback);
        Assert.False(list.FeedbackWarning);
        var toast = SaveToastProbe.Toast(list);
        Assert.NotNull(toast);
        Assert.Equal(NativeMessageKind.Success, toast!.Kind);
        Assert.True(toast.IsToast);
        Assert.Equal("VocabWordEdit_UpdatedSuccess", toast.Key);
        // On a phone the editor closes back to the list, as before.
        Assert.False(browser.IsFormOpen);

        SaveToastProbe.DismissToast(browser, toast.Id);
        Assert.Null(SaveToastProbe.Toast(browser.ListState));
    }

    [Fact]
    public async Task Save_BesideTheList_KeepsTheEditorOpenOnTheSavedWord()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(NativeSliceFixture.UserA));
        var wordId = fixture.WordId(NativeSliceFixture.UserA, 0);
        Assert.True(await browser.OpenWordAsync(wordId));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "edited meaning");

        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        Assert.True(browser.IsFormOpen);
        var edit = browser.EditState;
        Assert.Null(edit.ErrorKey);
        Assert.Equal(wordId, edit.Detail!.Word.Id);
        // Read again from the store: the saved meaning, and nothing left unsaved.
        Assert.Equal("edited meaning", edit.Detail.Draft.NativeTerm);
        Assert.Equal("edited meaning", edit.Draft!.NativeTerm);
        Assert.False(browser.HasUnsavedEdits);
        Assert.Equal("VocabWordEdit_UpdatedSuccess", SaveToastProbe.Toast(browser.ListState)?.Key);
        Assert.Null(browser.ListState.Feedback);
        Assert.Contains(browser.ListState.FilteredWords,
            word => word.Id == wordId && word.NativeTerm == "edited meaning");
    }

    [Fact]
    public async Task AddWord_BesideTheList_KeepsTheNewWordOpenAndSaysAdded()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(NativeSliceFixture.UserA));
        await browser.OpenNewWordAsync();
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "새단어");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "new word");

        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        Assert.True(browser.IsFormOpen);
        Assert.False(browser.IsCreatingWord);
        var edit = browser.EditState;
        Assert.Null(edit.ErrorKey);
        Assert.Equal("새단어", edit.Detail!.Word.TargetTerm);
        Assert.Equal("VocabWordEdit_AddedSuccess", SaveToastProbe.Toast(browser.ListState)?.Key);
        Assert.Contains(browser.ListState.FilteredWords, word => word.Id == edit.Detail.Word.Id);
    }

    [Fact]
    public async Task Save_WhenTheSavedWordCannotBeReadBack_ClosesTheEditorAndTheNextEditPersists()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var store = FailingReads.Wrap(fixture.Provider.GetRequiredService<INativeResourceStore>());
        using var browser = Create(fixture, store);
        Assert.True(await browser.OpenAsync(NativeSliceFixture.UserA));
        var wordId = fixture.WordId(NativeSliceFixture.UserA, 0);
        var wordCount = browser.ListState.FilteredWords.Count;
        Assert.True(await browser.OpenWordAsync(wordId));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "first edit");

        FailingReads.FailNext(store);
        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        // Saved, but the editor does not keep a stale draft (its old timestamp would conflict).
        Assert.False(browser.IsFormOpen);
        Assert.Equal("NativeVocabulary_WordLoadFailed", browser.ListState.Feedback);
        Assert.Contains(browser.ListState.FilteredWords,
            word => word.Id == wordId && word.NativeTerm == "first edit");

        // Opening the same word again reads it fresh, and the next edit saves.
        Assert.True(await browser.OpenWordAsync(wordId));
        Assert.Equal("first edit", browser.EditState.Draft!.NativeTerm);
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "second edit");
        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        Assert.Null(browser.EditState.ErrorKey);
        Assert.Equal("second edit", browser.EditState.Detail!.Draft.NativeTerm);
        Assert.Equal(wordCount, browser.ListState.FilteredWords.Count);
    }

    [Fact]
    public async Task AddWord_WhenTheNewWordCannotBeReadBack_ClosesTheEditorAndTheWordEditsOnce()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var store = FailingReads.Wrap(fixture.Provider.GetRequiredService<INativeResourceStore>());
        using var browser = Create(fixture, store);
        Assert.True(await browser.OpenAsync(NativeSliceFixture.UserA));
        var wordCount = browser.ListState.FilteredWords.Count;
        await browser.OpenNewWordAsync();
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "새단어");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "new word");

        FailingReads.FailNext(store);
        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        Assert.False(browser.IsFormOpen);
        Assert.Equal(wordCount + 1, browser.ListState.FilteredWords.Count);
        var added = browser.ListState.FilteredWords.Single(word => word.TargetTerm == "새단어");

        Assert.True(await browser.OpenWordAsync(added.Id));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "edited new word");
        await SaveToastProbe.SaveAsync(browser, keepEditorOpen: true);

        Assert.Null(browser.EditState.ErrorKey);
        Assert.Equal("edited new word", browser.EditState.Detail!.Draft.NativeTerm);
        Assert.Equal(wordCount + 1, browser.ListState.FilteredWords.Count);
    }

    // A store whose next read of one word fails once, as a dropped connection would.
    private class FailingReads : DispatchProxy
    {
        private INativeResourceStore _inner = null!;
        private int _failNext;

        public static INativeResourceStore Wrap(INativeResourceStore inner)
        {
            var proxy = Create<INativeResourceStore, FailingReads>();
            ((FailingReads)(object)proxy)._inner = inner;
            return proxy;
        }

        public static void FailNext(INativeResourceStore store) =>
            ((FailingReads)(object)store)._failNext = 1;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(INativeResourceStore.GetOwnedVocabularyAsync)
                && Interlocked.Exchange(ref _failNext, 0) == 1)
                throw new IOException("The connection dropped.");
            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture,
        INativeResourceStore? store = null) =>
        new(store ?? fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}

// The proof tests must build against code without the fix, so the members the fix adds are
// reached by name: without the fix they are missing and the assertions fail.
internal static class SaveToastProbe
{
    public static NativeMessage? Toast(VocabularyBrowserList list)
    {
        var property = typeof(VocabularyBrowserList).GetProperty("Toast");
        Assert.True(property is not null, "The list state has no Toast: a saved word is a row above the list.");
        return (NativeMessage?)property!.GetValue(list);
    }

    public static void DismissToast(VocabularyBrowser browser, long id)
    {
        var method = typeof(VocabularyBrowser).GetMethod(
            "DismissToast", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.True(method is not null, "The browser cannot dismiss a toast.");
        method!.Invoke(browser, [id]);
    }

    public static Task SaveAsync(VocabularyBrowser browser, bool keepEditorOpen)
    {
        var method = typeof(VocabularyBrowser).GetMethod(
            "SaveAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            [typeof(bool)]);
        Assert.True(method is not null, "The browser cannot keep its editor open after Save.");
        return (Task)method!.Invoke(browser, [keepEditorOpen])!;
    }
}
