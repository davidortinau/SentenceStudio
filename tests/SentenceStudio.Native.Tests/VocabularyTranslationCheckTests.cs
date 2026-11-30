using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The word editor's Check Translation (issue 495), through the shared browser and the real
/// store on isolated SQLite: the terms the editor shows are asked about as the owner, the
/// result names them, and a suggestion is stored only by the word's own Save. One case sends
/// the check through the real owner-bound gateway and its client, over the API's wire shape.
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
            NativeSliceFixture.UserB, "물", "water", "Korean", CancellationToken.None));

        Assert.Equal(calls, fixture.ResourceAi.Calls);
    }

    [Fact]
    public async Task Check_ThroughTheRealGatewayAndTheApisReply_ShowsTheSuggestion()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        // The real owner-bound gateway and its client, over an API that answers as
        // /api/v1/ai/chat does: nothing of the request or the reply is handed over in memory.
        var api = new ScriptedChatApi();
        fixture.ResourceAi.TranslationCheckThrough = new OwnerBoundNativeAiGateway(
            new OwnerToken(A), fixture.Preferences, fixture.UserScope, new Handlers(api),
            NullLogger<AiGatewayClient>.Instance, new Uri("https://api.example.invalid/"));
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "따라 말하다");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "do");

        await browser.CheckTranslationAsync();

        Assert.Equal("/api/v1/ai/chat", api.LastPath);
        // The name the API's allow-list is keyed by (AiResponseTypeRegistry).
        Assert.StartsWith("SentenceStudio.Services.DTOs.TranslationCheckDto,", api.LastResponseType);
        Assert.Contains("\"따라 말하다\"", api.LastMessage);
        var check = browser.EditState.TranslationCheck!;
        Assert.Equal((VocabularyTranslationCheckOutcome.Suggestion, "to repeat (after someone)"),
            (check.Outcome, check.Suggestion));
        Assert.Equal("\"do\" / \"따라 말하다\" / \"to repeat (after someone)\"",
            check.Message(key => key == "VocabWordEdit_TranslationSuggestion"
                ? "\"{0}\" / \"{1}\" / \"{2}\"" : key));
        Assert.True(browser.EditState.CanUseSuggestedTranslation);

        // An API that does not hold the type answers in prose: that is no result, and says so.
        api.KnowsTheType = false;
        await browser.CheckTranslationAsync();
        Assert.Equal(VocabularyTranslationCheckOutcome.Failed, browser.EditState.TranslationCheck!.Outcome);
    }

    [Fact]
    public async Task Check_AsksInTheLearnersOwnLanguage_FromTheOwnersProfile()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        await SetNativeLanguageAsync(fixture, A, " Spanish ");
        fixture.Activate(A);
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto
        {
            IsAccurate = true, SuggestedTranslation = "agua", Explanation = "Es correcto."
        };
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "물");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "agua");

        await browser.CheckTranslationAsync();

        // The owner's language, not the other profile's and not a constant.
        var prompt = fixture.ResourceAi.LastPrompt!;
        Assert.Contains("Its stored Spanish translation is \"agua\".", prompt);
        Assert.Contains("in Spanish.", prompt);
        Assert.DoesNotContain("English", prompt);
        Assert.Equal(VocabularyTranslationCheckOutcome.Accurate, browser.EditState.TranslationCheck!.Outcome);
        browser.UseSuggestedTranslation();
        Assert.Equal("agua", browser.EditState.Draft!.NativeTerm);

        // A profile with no native language: English.
        await SetNativeLanguageAsync(fixture, A, " ");
        await browser.CheckTranslationAsync();
        Assert.Contains("Its stored English translation is \"agua\".", fixture.ResourceAi.LastPrompt);
    }

    [Fact]
    public async Task Use_ASuggestionForAnotherTargetTermOrLanguage_IsNotApplied()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.ResourceAi.TranslationCheckResponse = new TranslationCheckDto
        {
            IsAccurate = false, SuggestedTranslation = "to repeat (after someone)"
        };
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        var wordId = fixture.WordId(A, 0);
        await browser.OpenWordAsync(wordId);
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "따라 말하다");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "do");
        await browser.CheckTranslationAsync();
        Assert.True(browser.EditState.CanUseSuggestedTranslation);

        // The target term changes after the result: the result stays to read, and is not applied.
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "물");
        Assert.Equal((VocabularyTranslationCheckOutcome.Suggestion, "따라 말하다"),
            (browser.EditState.TranslationCheck!.Outcome, browser.EditState.TranslationCheck.CheckedTarget));
        Assert.False(browser.EditState.CanUseSuggestedTranslation);
        browser.UseSuggestedTranslation();
        Assert.Equal(("물", "do"), (browser.EditState.Draft!.TargetTerm, browser.EditState.Draft.NativeTerm));

        // Back to the term that was checked (white space aside), it applies again; not in
        // another language.
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), " 따라 말하다 ");
        Assert.True(browser.EditState.CanUseSuggestedTranslation);
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.Language), "Japanese");
        Assert.False(browser.EditState.CanUseSuggestedTranslation);
        browser.UseSuggestedTranslation();
        Assert.Equal("do", browser.EditState.Draft!.NativeTerm);
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.Language), "Korean");

        // The target term changes while a check runs: its result is for the old term.
        fixture.ResourceAi.TranslationCheckGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var running = browser.CheckTranslationAsync();
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "물");
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.NativeTerm), "water");
        fixture.ResourceAi.TranslationCheckGate.SetResult();
        await running;
        Assert.Equal((VocabularyTranslationCheckOutcome.Suggestion, "따라 말하다"),
            (browser.EditState.TranslationCheck!.Outcome, browser.EditState.TranslationCheck.CheckedTarget));
        Assert.False(browser.EditState.CanUseSuggestedTranslation);
        browser.UseSuggestedTranslation();
        Assert.Equal(("물", "water"), (browser.EditState.Draft!.TargetTerm, browser.EditState.Draft.NativeTerm));

        await browser.SaveAsync();
        using var scope = fixture.Scope();
        var stored = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().SingleAsync(word => word.Id == wordId);
        Assert.Equal(("물", "water"), (stored.TargetLanguageTerm, stored.NativeLanguageTerm));
    }

    private static async Task SetNativeLanguageAsync(
        NativeSliceFixture fixture, string owner, string language)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.SingleAsync(user => user.Id == owner);
        profile.NativeLanguage = language;
        await db.SaveChangesAsync();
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

    /// <summary>
    /// The API's chat route as the client meets it: the structured reply, serialized as the
    /// route does (JsonSerializer.Serialize(value, type) inside "response"), for a type its
    /// allow-list holds, and prose for one it does not.
    /// </summary>
    private sealed class ScriptedChatApi : HttpMessageHandler
    {
        public bool KnowsTheType { get; set; } = true;
        public string? LastPath { get; private set; }
        public string? LastResponseType { get; private set; }
        public string? LastMessage { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastPath = request.RequestUri?.AbsolutePath;
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            LastResponseType = body.RootElement.GetProperty("responseType").GetString();
            LastMessage = body.RootElement.GetProperty("message").GetString();
            var typed = KnowsTheType && LastResponseType?.Split(',')[0].Trim()
                == "SentenceStudio.Services.DTOs.TranslationCheckDto";
            var response = typed
                ? JsonSerializer.Serialize(new TranslationCheckDto
                {
                    IsAccurate = false,
                    SuggestedTranslation = "to repeat (after someone)",
                    Explanation = "The phrase means saying something after another person."
                }, typeof(TranslationCheckDto))
                : "No, that is not right: it means to repeat after someone.";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { response })
            };
        }
    }

    private sealed class Handlers(HttpMessageHandler handler) : IHttpMessageHandlerFactory
    {
        public HttpMessageHandler CreateHandler(string name) => handler;
    }

    /// <summary>A signed-in owner whose token names them, as the gateway's guard requires.</summary>
    private sealed class OwnerToken(string owner) : IAuthService
    {
        private readonly string _token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim(AuthClaimTypes.UserProfileId, owner)],
            expires: DateTime.UtcNow.AddHours(1)));
        public bool IsSignedIn => true;
        public string? UserName => null;
        public Task<string?> GetAccessTokenAsync(string[] scopes) => Task.FromResult<string?>(_token);
        public Task<AuthResult?> SignInAsync() => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> SignInAsync(string email, string password) => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            Task.FromResult<AuthResult?>(null);
        public Task SignOutAsync() => Task.CompletedTask;
        public Task<bool> DeleteAccountAsync() => Task.FromResult(false);
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) => Task.FromResult(false);
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(false);
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
