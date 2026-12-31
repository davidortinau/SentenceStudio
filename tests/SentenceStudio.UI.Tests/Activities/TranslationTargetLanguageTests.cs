using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using TranslationPage = SentenceStudio.WebUI.Pages.Translation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The Translation page named Korean whatever the learner studied. It now decides the language
/// as the native presenter does: the resource's language, else the learner's studied language,
/// and says it in the interface language.
/// </summary>
public sealed class TranslationTargetLanguageTests : IDisposable
{
    private readonly System.Globalization.CultureInfo _culture = System.Globalization.CultureInfo.CurrentCulture;
    private readonly System.Globalization.CultureInfo _uiCulture = System.Globalization.CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        System.Globalization.CultureInfo.CurrentCulture = _culture;
        System.Globalization.CultureInfo.CurrentUICulture = _uiCulture;
    }

    private static TranslationResponse Sentences() => new()
    {
        Sentences =
        [
            new TranslationDto { SentenceText = "El mar es azul.", RecommendedTranslation = "The sea is blue.", TranslationVocabulary = ["mar"] },
        ]
    };

    [Theory]
    [InlineData("en", "Your sentence in Spanish")]
    [InlineData("ko", "스페인어 문장")]
    public async Task WithFocusWordsAndNoResource_TheLearnersStudiedLanguageIsNamed(string culture, string label)
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        await StudyAsync(fixture, ActivityPageFixture.OwnerA, "Spanish");
        await StudyAsync(fixture, ActivityPageFixture.OwnerB, "French");
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("mar", "sea"));
        await SpanishAsync(fixture, words[0].Id);

        var (id, page) = await OpenAsync(fixture, resourceId: null, focusIds: words[0].Id);

        Members.Get<string>(page, "targetLanguage").Should().Be("Spanish", "the signed-in learner studies Spanish, the other learner French");
        fixture.Renderer.TryGetAttribute(id, "id", "translation-input", "aria-label", out var shown).Should().BeTrue();
        shown.Should().Be(label);
    }

    [Fact]
    public async Task AResourceWithALanguage_NamesThatLanguage()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        await StudyAsync(fixture, ActivityPageFixture.OwnerA, "Spanish");
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));

        var (_, page) = await OpenAsync(fixture, resource.Id, focusIds: null);

        Members.Get<string>(page, "targetLanguage").Should().Be("Korean", "the resource is Korean");
    }

    [Fact]
    public async Task AnotherLearnersResource_DoesNotDecideTheLanguage()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        await StudyAsync(fixture, ActivityPageFixture.OwnerA, "Spanish");
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerB, ("바다", "sea"));

        var (_, page) = await OpenAsync(fixture, resource.Id, focusIds: null);

        Members.Get<string>(page, "targetLanguage").Should().Be("Spanish");
    }

    private static async Task<(int Id, TranslationPage Page)> OpenAsync(
        ActivityPageFixture fixture, string? resourceId, string? focusIds)
    {
        var (id, page) = await fixture.Renderer.RenderAsync<TranslationPage>();
        fixture.Ai.Respond = type => type == typeof(TranslationResponse) ? Sentences() : null;
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Members.Set(page, "ResourceIdParam", resourceId);
            Members.Set(page, "FocusVocabularyIdsParam", focusIds);
        });
        await fixture.Renderer.InvokeAsync(page, "LoadSentences");
        await fixture.Renderer.InvokeAsync(page, "StartFromIntro");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return (id, page);
    }

    // The fixture seeds Korean words; the sentences come from words in the language studied.
    private static async Task SpanishAsync(ActivityPageFixture fixture, string wordId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = await db.VocabularyWords.FindAsync(wordId);
        word!.Language = "Spanish";
        await db.SaveChangesAsync();
    }

    private static async Task StudyAsync(ActivityPageFixture fixture, string owner, string language)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.FindAsync(owner);
        profile!.TargetLanguage = language;
        await db.SaveChangesAsync();
    }
}
