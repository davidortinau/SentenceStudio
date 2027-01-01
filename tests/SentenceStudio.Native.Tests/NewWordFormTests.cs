using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Tests;

/// <summary>The Library's Add Word over whatever page is open: one form, its own browser, and what it saved.</summary>
public sealed class NewWordFormTests : IDisposable
{
    private const string A = NativeSliceFixture.UserA;
    private readonly NativeSliceFixture _fixture = new();
    private readonly List<VocabularyBrowser> _made = [];

    public void Dispose() => _fixture.Dispose();

    private async Task<NewWordForm<VocabularyBrowser>> FormAsync()
    {
        await _fixture.SeedAsync(A);
        _fixture.Activate(A);
        return new(() =>
        {
            var browser = new VocabularyBrowser(_fixture.Provider.GetRequiredService<INativeResourceStore>(), _fixture.UserScope,
                _fixture.Preferences, new ScratchQuizMedia(), NullLogger<VocabularyBrowser>.Instance, key => key);
            _made.Add(browser);
            return browser;
        });
    }

    private static void Fill(VocabularyBrowser browser, string term)
    {
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), term);
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), term);
    }

    [Fact]
    public async Task ASecondWordOpenedWhileTheFirstIsStillSaving_LosesNeitherWhatWasSavedNorTheSecondForm()
    {
        using var form = await FormAsync();
        Assert.True(await form.OpenAsync(A));
        Fill(form.Open!, "하나");

        var saving = form.SaveAsync();
        // The saved form is away while its browser still reads the words again.
        for (var turn = 0; form.Open is not null && turn < 1000; turn++)
            await Task.Delay(1);
        Assert.True(await form.OpenAsync(A));
        Fill(form.Open!, "둘");

        Assert.Equal("VocabWordEdit_AddedSuccess", (await saving)!.Message);
        Assert.Equal("둘", form.Open!.EditState.Draft!.TargetTerm);
        Assert.NotNull(await form.SaveAsync());
        Assert.Null(form.Open);
        Assert.False(form.IsSaving);
        var words = (await _fixture.Provider.GetRequiredService<INativeResourceStore>().ListOwnedVocabularyAsync(A, default)).Words;
        Assert.Contains(words, word => word.TargetTerm == "하나");
        Assert.Contains(words, word => word.TargetTerm == "둘");
    }

    [Fact]
    public async Task AnotherPageIsWanted_AnEmptyFormCloses_AndOneWithSomethingInItAsks()
    {
        using var form = await FormAsync();
        Assert.True(form.TryLeave());
        await form.OpenAsync(A);
        Assert.True(form.TryLeave());
        Assert.Null(form.Open);

        await form.OpenAsync(A);
        form.Open!.ChangeDraft(nameof(NativeVocabularyEditDraft.Tags), "sea");
        Assert.False(form.TryLeave());
        Assert.Equal(VocabularyBrowser.SaveBeforeOpeningAnotherKey, form.Open!.EditState.ErrorKey);
        form.Close();
        Assert.True(form.TryLeave());
    }

    [Fact]
    public async Task ARefusedSave_KeepsTheForm_AndAnotherOwnerOpensNothing()
    {
        using var form = await FormAsync();
        Assert.False(await form.OpenAsync(NativeSliceFixture.UserB));
        await form.OpenAsync(A);

        Assert.Null(await form.SaveAsync());
        Assert.Equal("VocabWordEdit_BothRequired", form.Open!.EditState.ErrorKey);
    }

    [Fact]
    public async Task AWordAddedToTheOpenResource_AppearsInIt_AndWhatIsTypedThereStays()
    {
        using var form = await FormAsync();
        var resource = _fixture.Resources;
        var id = _fixture.ResourceId(A);
        await resource.OpenAsync(id);
        resource.BeginEdit();
        resource.ChangeDraft(NativeResourceField.Title, "A title not saved yet");
        var before = resource.Detail.Resource!.VocabularyCount;

        await form.OpenAsync(A);
        Fill(form.Open!, "강");
        form.Open!.ToggleResource(id, true);
        Assert.Equal([id], (await form.SaveAsync())!.ResourceIds);
        Assert.Equal(NativeResourceMutationResult.Success, await resource.RefreshVocabularyAsync());

        Assert.Equal(before + 1, resource.Detail.Resource!.VocabularyCount);
        Assert.Contains(resource.Detail.Resource.Vocabulary, word => word.TargetTerm == "강");
        Assert.Equal("A title not saved yet", resource.Detail.Draft!.Title);
        Assert.Equal(NativeResourceDetailPhase.Ready, resource.Detail.Phase);
    }
}
