using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The word editor's Check Translation (issue 495), through the shared browser and the real
/// store on isolated SQLite: the terms the editor shows are asked about as the owner, the
/// result names them, and a suggestion is stored only by the word's own Save.
/// </summary>
public sealed class VocabularyTranslationCheckTests
{
    private const string A = NativeSliceFixture.UserA;

    [Fact]
    public async Task Check_AWrongTranslation_SuggestsABetterOne_UseFillsTheField_SaveStoresIt()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto
        {
            IsAccurate = false,
            SuggestedTranslation = " to repeat (after someone) ",
            Explanation = "The phrase means saying something after another person."
        };
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        var wordId = fixture.WordId(A, 0);
        await browser.OpenWordAsync(wordId);
        // The check asks about what the editor shows, typed or stored.
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "따라 말하다");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "do");
        Assert.True(browser.EditState.CanCheckTranslation);

        await browser.CheckTranslationAsync();

        var check = browser.EditState.TranslationCheck!;
        Assert.False(check.Checking);
        Assert.Equal((VocabularyTranslationCheckOutcome.Suggestion, "따라 말하다", "do",
                "to repeat (after someone)"),
            (check.Outcome, check.CheckedTarget, check.CheckedNative, check.Suggestion));
        Assert.Equal("The phrase means saying something after another person.", check.Explanation);
        Assert.False(check.IsError);
        Assert.Equal("\"do\" / \"따라 말하다\" / \"to repeat (after someone)\"",
            check.Message(key => key == "VocabWordEdit_TranslationSuggestion"
                ? "\"{0}\" / \"{1}\" / \"{2}\"" : key));
        Assert.Equal(A, fixture.ResourceAi.LastOwner);
        Assert.Contains("\"따라 말하다\"", fixture.ResourceAi.LastPrompt);
        Assert.Contains("\"do\"", fixture.ResourceAi.LastPrompt);
        Assert.Contains("Korean", fixture.ResourceAi.LastPrompt);
        // Nothing is stored by the check itself.
        Assert.Equal("do", browser.EditState.Draft!.NativeTerm);

        browser.UseSuggestedTranslation();
        Assert.Equal("to repeat (after someone)", browser.EditState.Draft!.NativeTerm);
        Assert.Equal(VocabularyTranslationCheckOutcome.None,
            browser.EditState.TranslationCheck!.Outcome);
        Assert.True(browser.HasUnsavedEdits);
        using (var scope = fixture.Scope())
            Assert.NotEqual("to repeat (after someone)", (await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>().VocabularyWords.AsNoTracking()
                .SingleAsync(word => word.Id == wordId)).NativeLanguageTerm);

        await browser.SaveAsync();
        using (var scope = fixture.Scope())
            Assert.Equal("to repeat (after someone)", (await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>().VocabularyWords.AsNoTracking()
                .SingleAsync(word => word.Id == wordId)).NativeLanguageTerm);
    }

    [Fact]
    public async Task Check_ARightTranslation_SaysSo_AndOffersNothingToUse()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        var native = browser.EditState.Draft!.NativeTerm;
        // "Inaccurate" with the learner's own translation back is not a correction.
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto
        {
            IsAccurate = false, SuggestedTranslation = native.ToUpperInvariant(), Explanation = " "
        };

        await browser.CheckTranslationAsync();

        var check = browser.EditState.TranslationCheck!;
        Assert.Equal((VocabularyTranslationCheckOutcome.Accurate, native, null, null),
            (check.Outcome, check.CheckedNative, check.Suggestion, check.Explanation));
        browser.UseSuggestedTranslation();
        Assert.Equal(native, browser.EditState.Draft!.NativeTerm);
        Assert.False(browser.HasUnsavedEdits);
    }

    [Fact]
    public async Task Check_NoReplyOrAFailure_SaysItCouldNotBeChecked_AndCanRunAgain()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));

        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Failed, browser.EditState.TranslationCheck!.Outcome);
        Assert.True(browser.EditState.TranslationCheck!.IsError);
        Assert.Equal("VocabWordEdit_CheckTranslationFailed",
            browser.EditState.TranslationCheck!.Message(key => key));

        // "Inaccurate" with nothing better to offer is no usable reply either.
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto { IsAccurate = false };
        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Failed, browser.EditState.TranslationCheck!.Outcome);

        fixture.ResourceAi.TranslationCheckFailure = new HttpRequestException("offline");
        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Failed, browser.EditState.TranslationCheck!.Outcome);
        Assert.True(browser.EditState.CanCheckTranslation);

        fixture.ResourceAi.TranslationCheckFailure = null;
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto { IsAccurate = true };
        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Accurate, browser.EditState.TranslationCheck!.Outcome);
    }

    [Fact]
    public async Task Check_NeedsBothTerms_AndAnExistingWord_AndEndsWithTheWord()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto
        {
            IsAccurate = false, SuggestedTranslation = "better"
        };
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        var calls = fixture.ResourceAi.Calls;

        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "  ");
        Assert.False(browser.EditState.CanCheckTranslation);
        await browser.CheckTranslationAsync();
        Assert.Equal(calls, fixture.ResourceAi.Calls);
        Assert.Equal(VocabularyTranslationCheckOutcome.None, browser.EditState.TranslationCheck!.Outcome);

        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "worse");
        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Suggestion, browser.EditState.TranslationCheck!.Outcome);
        browser.DiscardEdits();

        // Another word: the last word's result and suggestion do not follow.
        await browser.OpenWordAsync(fixture.WordId(A, 1));
        Assert.Equal(VocabularyTranslationCheckOutcome.None, browser.EditState.TranslationCheck!.Outcome);
        var native = browser.EditState.Draft!.NativeTerm;
        browser.UseSuggestedTranslation();
        Assert.Equal(native, browser.EditState.Draft!.NativeTerm);
    }

    [Fact]
    public async Task Check_WithoutAnAiGateway_SaysItCouldNotBeChecked()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));

        await browser.CheckTranslationAsync();

        Assert.Equal(VocabularyTranslationCheckOutcome.Failed, browser.EditState.TranslationCheck!.Outcome);
    }

    [Fact]
    public async Task Store_RefusesACheckForAnOwnerWhoIsNotActive()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        var store = fixture.Provider.GetRequiredService<INativeResourceStore>();
        var calls = fixture.ResourceAi.Calls;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CheckOwnedTranslationAsync(
            NativeSliceFixture.UserB, "물", "water", "Korean", "English", CancellationToken.None));

        Assert.Equal(calls, fixture.ResourceAi.Calls);
    }

    [Theory]
    [InlineData(true, "anything", "do", true, null)]
    [InlineData(false, "to repeat", "do", false, "to repeat")]
    [InlineData(false, " Do ", "do", true, null)]
    public void Reply_IsReadTheSameWayByEveryClient(
        bool accurate, string suggested, string native, bool expectedAccurate, string? expectedSuggestion)
    {
        var result = VocabularyTranslationCheck.ToResult(new TranslationCheckDto
        {
            IsAccurate = accurate, SuggestedTranslation = suggested
        }, native);

        Assert.Equal((expectedAccurate, expectedSuggestion),
            (result!.IsAccurate, result.SuggestedTranslation));
        Assert.Null(VocabularyTranslationCheck.ToResult(null, native));
        Assert.Null(VocabularyTranslationCheck.ToResult(
            new TranslationCheckDto { IsAccurate = false, SuggestedTranslation = new string('x', 501) }, native));
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
