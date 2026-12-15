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
        Assert.NotNull(list.Toast);
        Assert.Equal(NativeMessageKind.Success, list.Toast!.Kind);
        Assert.True(list.Toast.IsToast);
        Assert.Equal("VocabWordEdit_UpdatedSuccess", list.Toast.Key);
        // On a phone the editor closes back to the list, as before.
        Assert.False(browser.IsFormOpen);

        browser.DismissToast(list.Toast.Id);
        Assert.Null(browser.ListState.Toast);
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

        await browser.SaveAsync(keepEditorOpen: true);

        Assert.True(browser.IsFormOpen);
        var edit = browser.EditState;
        Assert.Null(edit.ErrorKey);
        Assert.Equal(wordId, edit.Detail!.Word.Id);
        // Read again from the store: the saved meaning, and nothing left unsaved.
        Assert.Equal("edited meaning", edit.Detail.Draft.NativeTerm);
        Assert.Equal("edited meaning", edit.Draft!.NativeTerm);
        Assert.False(browser.HasUnsavedEdits);
        Assert.Equal("VocabWordEdit_UpdatedSuccess", browser.ListState.Toast?.Key);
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

        await browser.SaveAsync(keepEditorOpen: true);

        Assert.True(browser.IsFormOpen);
        Assert.False(browser.IsCreatingWord);
        var edit = browser.EditState;
        Assert.Null(edit.ErrorKey);
        Assert.Equal("새단어", edit.Detail!.Word.TargetTerm);
        Assert.Equal("VocabWordEdit_AddedSuccess", browser.ListState.Toast?.Key);
        Assert.Contains(browser.ListState.FilteredWords, word => word.Id == edit.Detail.Word.Id);
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
