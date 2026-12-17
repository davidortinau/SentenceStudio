using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using ReferenceSection = SentenceStudio.WebUI.Components.ReferenceSentencesSection;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 782: with Hide reference sentence translations until tapped on, the word editor shows
/// each reference sentence without its translation, a Show translation button reveals that one
/// sentence's translation, and the next time the word opens they are hidden again. Off, the
/// translations show as before. The shared section the web app and the MAUI heads both run.
/// </summary>
public sealed class ReferenceSentenceTranslationHidingTests
{
    // The preference's stored key, so this test reads it as the hosts store it.
    private const string HideKey = "vocab_quiz_hide_reference_translations";

    [Theory]
    [InlineData("en", "Show translation")]
    [InlineData("ko", "번역 보기")]
    public async Task HiddenTranslations_ShowOnlyWhenTapped_AndHideAgainWhenTheWordOpensAgain(
        string culture, string showLabel)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            await using var fixture = await CreateAsync();
            fixture.Preferences.Set(HideKey, true);
            var (word, first, _) = await SeedWordWithSentencesAsync(fixture);

            var (id, _) = await RenderAsync(fixture, word);
            var text = fixture.Renderer.RenderedText(id);
            text.Should().Contain("바다가 넓어요").And.Contain("하늘이 파래요", "the sentences themselves still show");
            text.Should().NotContain("The sea is wide").And.NotContain("The sky is blue",
                "a hidden translation is not in the page at all, so a screen reader does not read it");
            text.Should().Contain(showLabel, "the reveal button is labelled in the UI language");

            await fixture.Renderer.ClickElementAsync(id, "id", $"ref-sentence-{first.Id}-reveal");

            text = fixture.Renderer.RenderedText(id);
            text.Should().Contain("The sea is wide", "the tapped sentence shows its translation");
            text.Should().NotContain("The sky is blue", "only the tapped sentence is revealed");

            // Opening the word again starts hidden again.
            var (again, _) = await RenderAsync(fixture, word);
            fixture.Renderer.RenderedText(again).Should().NotContain("The sea is wide");
            fixture.Renderer.Unhandled.Should().BeEmpty();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task WithTheSettingOff_TranslationsShowAtOnce()
    {
        await using var fixture = await CreateAsync();
        var (word, _, _) = await SeedWordWithSentencesAsync(fixture);

        var (id, _) = await RenderAsync(fixture, word);

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain("The sea is wide").And.Contain("The sky is blue");
        text.Should().NotContain("Show translation");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    // The setting is the learner's row (docs/settings-by-language.md): a change made on another
    // device reaches this one as a row, and the word editor reads it when it opens.
    [Fact]
    public async Task ASettingChangedOnAnotherDevice_IsReadWhenTheWordOpens_ForThatLearnerOnly()
    {
        await using var fixture = await CreateAsync();
        var (word, _, _) = await SeedWordWithSentencesAsync(fixture);
        var (before, _) = await RenderAsync(fixture, word);
        fixture.Renderer.RenderedText(before).Should().Contain("The sea is wide");

        // As a sync or the server's database delivers it: the row alone, no preference written.
        (await fixture.Services.GetRequiredService<UserProfileRepository>().SetLanguageSettingAsync(
            ActivityPageFixture.OwnerA, SentenceStudio.Contracts.Profiles.LearnerSettings.AllLanguages,
            SentenceStudio.Contracts.Profiles.LearnerSettings.ReferenceTranslationsHidden,
            SentenceStudio.Contracts.Profiles.LearnerSettings.Yes)).Should().BeTrue();
        fixture.Preferences.Get(HideKey, false).Should().BeFalse("nothing has applied the row yet");

        var (after, _) = await RenderAsync(fixture, word);

        fixture.Renderer.RenderedText(after).Should().NotContain("The sea is wide").And.Contain("Show translation");

        // The other learner on this device opens a word: the first learner's value is not theirs.
        fixture.Preferences.ActiveId = ActivityPageFixture.OwnerB;
        await RenderAsync(fixture, word);

        fixture.Preferences.Get(HideKey, true).Should().BeFalse();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static Task<(int Id, ReferenceSection Component)> RenderAsync(ActivityPageFixture fixture, VocabularyWord word) =>
        fixture.Renderer.RenderAsync<ReferenceSection>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Word"] = word }));

    private static async Task<(VocabularyWord Word, ExampleSentence First, ExampleSentence Second)> SeedWordWithSentencesAsync(
        ActivityPageFixture fixture)
    {
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var word = words[0];
        var first = Sentence(word, "바다가 넓어요.", "The sea is wide.", isCore: true, DateTime.UtcNow.AddMinutes(-2));
        var second = Sentence(word, "하늘이 파래요.", "The sky is blue.", isCore: false, DateTime.UtcNow.AddMinutes(-1));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.ExampleSentences.AddRange(first, second);
        await db.SaveChangesAsync();
        return (word, first, second);
    }

    private static ExampleSentence Sentence(VocabularyWord word, string target, string native, bool isCore, DateTime at) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserProfileId = ActivityPageFixture.OwnerA,
        VocabularyWordId = word.Id,
        TargetSentence = target,
        NativeSentence = native,
        IsCore = isCore,
        Source = ExampleSentenceSource.UserAuthored,
        Status = ExampleSentenceStatus.Curated,
        CreatedAt = at,
        UpdatedAt = at,
    };

    private static Task<ActivityPageFixture> CreateAsync() =>
        ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddScoped<ExampleSentenceRepository>();
            services.AddSingleton<VocabularyExampleGenerationService>();
        });
}
