using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using WordEditPage = SentenceStudio.WebUI.Pages.VocabularyWordEdit;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Check Translation in the web and MAUI word editor (issue 495), as the native editor has it:
/// the shared prompt with the terms as shown, the word's language and the learner's own
/// language; the verdict in words; a suggestion goes into the field and only Save stores it.
/// The AI is the fixture's scripted gateway, never a live model.
/// </summary>
public sealed class VocabularyWordEditTranslationCheckTests : IDisposable
{
    private readonly System.Globalization.CultureInfo _culture = System.Globalization.CultureInfo.CurrentCulture;
    private readonly System.Globalization.CultureInfo _uiCulture = System.Globalization.CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        System.Globalization.CultureInfo.CurrentCulture = _culture;
        System.Globalization.CultureInfo.CurrentUICulture = _uiCulture;
    }

    [Fact]
    public async Task AnAccurateTranslation_IsSaidInWords_WithTheReason_AndNothingIsSaved()
    {
        await using var fixture = await CreateAsync();
        await NativeLanguageAsync(fixture, ActivityPageFixture.OwnerB, "Spanish");
        var (id, page, word) = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => new TranslationCheckDto { IsAccurate = true, SuggestedTranslation = "sea", Explanation = "It means the sea." };

        await fixture.Renderer.ClickElementAsync(id, "id", "vocab-translation-check");

        var prompt = fixture.Ai.Prompts.Should().ContainSingle().Subject;
        prompt.Should().Contain("the Korean word or phrase \"바다\"").And.Contain("Its stored English translation is \"sea\"",
            "the learner's own language is theirs, not the other learner's Spanish");
        (await MessageAsync(fixture, page)).Should().Be("\"sea\" is a good translation of \"바다\".");
        Members.Get<object>(page, "translationCheck").Should().BeEquivalentTo(new { Explanation = "It means the sea." });
        fixture.Renderer.TryGetAttribute(id, "id", "vocab-translation-explanation", "class", out _).Should().BeTrue();
        Members.Get<object>(page, "translationCheck").Should().BeEquivalentTo(new { Suggestion = (string?)null },
            "an accurate translation offers nothing to use");
        (await StoredNativeAsync(fixture, word.Id)).Should().Be("sea");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("en", "\"sea\" may not be the right translation of \"바다\". Suggested: \"ocean\".")]
    [InlineData("ko", "\"sea\"은(는) \"바다\"의 올바른 번역이 아닐 수 있습니다. 제안: \"ocean\".")]
    public async Task ASuggestion_GoesIntoTheField_AndOnlySaveStoresIt(string culture, string message)
    {
        await using var fixture = await CreateAsync();
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (id, page, word) = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => new TranslationCheckDto { IsAccurate = false, SuggestedTranslation = "ocean", Explanation = "Broader." };

        await fixture.Renderer.ClickElementAsync(id, "id", "vocab-translation-check");

        (await MessageAsync(fixture, page)).Should().Be(message);
        await fixture.Renderer.ClickElementAsync(id, "id", "vocab-translation-use");

        Members.Get<string>(page, "nativeLanguageTerm").Should().Be("ocean");
        Members.Get<object?>(page, "translationCheck").Should().BeNull("the result is used");
        (await StoredNativeAsync(fixture, word.Id)).Should().Be("sea", "nothing is saved until Save");

        await fixture.Renderer.InvokeAsync(page, "SaveWord");
        (await StoredNativeAsync(fixture, word.Id)).Should().Be("ocean");
    }

    [Fact]
    public async Task ASuggestion_ForATermThatHasSinceChanged_IsNotUsed()
    {
        await using var fixture = await CreateAsync();
        var (id, page, _) = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => new TranslationCheckDto { IsAccurate = false, SuggestedTranslation = "ocean" };
        await fixture.Renderer.ClickElementAsync(id, "id", "vocab-translation-check");

        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "targetLanguageTerm", "산"));
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        fixture.Renderer.TryGetAttribute(id, "id", "vocab-translation-use", "disabled", out var disabled).Should().BeTrue();
        disabled.Should().Be("True");
        await fixture.Renderer.InvokeAsync(page, "UseSuggestedTranslation");
        Members.Get<string>(page, "nativeLanguageTerm").Should().Be("sea");
    }

    [Theory]
    [InlineData(true, "en", "The translation could not be checked. Try again.")]
    [InlineData(false, "en", "The translation could not be checked. Try again.")]
    [InlineData(true, "ko", "번역을 확인하지 못했습니다. 다시 시도하세요.")]
    public async Task AFailureOrNoUsableReply_SaysSo(bool throws, string culture, string message)
    {
        await using var fixture = await CreateAsync();
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (id, page, _) = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => throws ? throw new HttpRequestException("AI unavailable") : null;

        await fixture.Renderer.ClickElementAsync(id, "id", "vocab-translation-check");

        (await MessageAsync(fixture, page)).Should().Be(message);
        fixture.Renderer.TryGetAttribute(id, "id", "vocab-translation-result", "class", out var css).Should().BeTrue();
        css.Should().Contain("text-danger");
        Members.Get<bool>(page, "isCheckingTranslation").Should().BeFalse();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutBothTerms_ThereIsNothingToCheck()
    {
        await using var fixture = await CreateAsync();
        var (id, page, _) = await OpenAsync(fixture);
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "nativeLanguageTerm", " "));
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        fixture.Renderer.TryGetAttribute(id, "id", "vocab-translation-check", "disabled", out var disabled).Should().BeTrue();
        disabled.Should().Be("True");
        await fixture.Renderer.InvokeAsync(page, "CheckTranslationAsync");
        fixture.Ai.Prompts.Should().BeEmpty();
    }

    // The message the result paragraph shows, read from the page as it draws it.
    private static Task<string?> MessageAsync(ActivityPageFixture fixture, WordEditPage page) =>
        fixture.Renderer.Dispatcher.InvokeAsync(() => (string?)typeof(WordEditPage)
            .GetMethod("TranslationCheckMessage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(page, null));

    private static async Task<(int Id, WordEditPage Page, VocabularyWord Word)> OpenAsync(ActivityPageFixture fixture)
    {
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (id, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        fixture.Toasts.Clear();
        return (id, page, words[0]);
    }

    private static async Task<string?> StoredNativeAsync(ActivityPageFixture fixture, string wordId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.VocabularyWords.FindAsync(wordId))?.NativeLanguageTerm;
    }

    private static async Task NativeLanguageAsync(ActivityPageFixture fixture, string owner, string language)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.UserProfiles.FindAsync(owner))!.NativeLanguage = language;
        await db.SaveChangesAsync();
    }

    private static Task<ActivityPageFixture> CreateAsync() =>
        ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<StreamHistoryRepository>();
            services.AddSingleton<SpeechVoicePreferences>();
            // The reference sentences card on the same page.
            services.AddSingleton<VocabularyExampleGenerationService>();
        });
}
