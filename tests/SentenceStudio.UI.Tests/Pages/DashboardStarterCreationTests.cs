using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using SentenceStudio.UI.Tests.Activities;
using IndexPage = SentenceStudio.WebUI.Pages.Index;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The dashboard's Quick Start on the real page, repositories and scratch SQLite (issue 809):
/// a learner whose target language has no vetted starter set is told so and nothing is saved,
/// instead of being handed Korean words tagged with their own language.
/// </summary>
public sealed class DashboardStarterCreationTests
{
    private static readonly BlazorLocalizationService Text = new();

    private static readonly string[] OriginalKoreanWords =
    [
        "안녕하세요", "감사합니다", "네", "아니요", "물", "밥", "사람", "친구", "학교", "집",
        "좋아요", "많이", "지금", "오늘", "내일", "먹다", "가다", "오다", "하다", "보다",
    ];

    [Theory]
    [InlineData("Spanish")]
    [InlineData("French")]
    public async Task CreateStarter_ForALanguageWithoutAVettedSet_SavesNothingAndSaysSo(string language)
    {
        await using var fixture = await CreateFixtureAsync(language);
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty("no word of another language is saved as the learner's");
        (await fixture.RowsAsync<SkillProfile>()).Should().BeEmpty();
        (await fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
        Members.Get<string?>(page, "starterError").Should().Be(string.Format(Text["Dashboard_StarterUnavailable"], language));
        Members.Get<bool>(page, "isNewUser").Should().BeTrue("the learner stays on Welcome");
        fixture.Renderer.RenderedText(id).Should().Contain(language);

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");
        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty("trying again still writes nothing");
    }

    [Theory]
    [InlineData("Spanish")]
    [InlineData("French")]
    public async Task Welcome_ForALanguageWithoutAVettedSet_DoesNotOfferQuickStartInKorean(string language)
    {
        await using var fixture = await CreateFixtureAsync(language);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().NotContain("Korean", "the learner studies " + language);
        text.Should().NotContain(Text["Dashboard_QuickStart"], "a card whose button creates nothing is not offered");
        text.Should().NotContain(Text["Dashboard_CreateStarterResource"]);
        text.Should().Contain(Text["Dashboard_CreateYourOwn"], "adding their own resource stays on offer");
    }

    [Fact]
    public async Task Welcome_ForKorean_KeepsTheQuickStartCardAndItsKoreanText()
    {
        await using var fixture = await CreateFixtureAsync("Korean");
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain(Text["Dashboard_QuickStart"]);
        text.Should().Contain(Text["Dashboard_QuickStartDescription"]);
        text.Should().Contain(Text["Dashboard_CreateStarterResource"]);
    }

    [Fact]
    public async Task Welcome_WithoutATargetLanguage_KeepsQuickStartWithTheNeutralText()
    {
        await using var fixture = await CreateFixtureAsync("");
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain(Text["NativeDashboard_QuickStartDescription"]);
        text.Should().NotContain("Korean");
    }

    [Fact]
    public async Task CreateStarter_ForKorean_SavesAndLinksTheOriginalTwentyWords()
    {
        await using var fixture = await CreateFixtureAsync("Korean");
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        var words = await fixture.RowsAsync<VocabularyWord>();
        words.Select(w => w.TargetLanguageTerm).Should().BeEquivalentTo(OriginalKoreanWords);
        words.Should().OnlyContain(w => w.Language == "Korean" && w.UserProfileId == ActivityPageFixture.OwnerA);
        var resource = (await fixture.RowsAsync<LearningResource>()).Single();
        resource.Title.Should().Be("Korean Starter Pack");
        resource.UserProfileId.Should().Be(ActivityPageFixture.OwnerA);
        (await fixture.RowsAsync<ResourceVocabularyMapping>())
            .Where(m => m.ResourceId == resource.Id).Select(m => m.VocabularyWordId)
            .Should().BeEquivalentTo(words.Select(w => w.Id));
        Members.Get<bool>(page, "isNewUser").Should().BeFalse();
        Members.Get<string?>(page, "starterError").Should().BeNull();
    }

    [Fact]
    public async Task CreateStarter_WithoutATargetLanguage_GoesToOnboardingWithoutSavingAnything()
    {
        await using var fixture = await CreateFixtureAsync("");
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        fixture.Navigation.Visited.Should().Contain(uri => uri.Contains("onboarding"));
        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty();
        (await fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
    }

    [Fact]
    public async Task CreateStarter_WithAStarterAlreadyThere_KeepsItAndSavesNoSecondPack()
    {
        await using var fixture = await CreateFixtureAsync("Spanish");
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(new LearningResource
            {
                Id = Guid.NewGuid().ToString(), Title = "Spanish Starter Pack", MediaType = "Vocabulary List",
                Language = "Spanish", Tags = "starter,beginner,spanish", UserProfileId = ActivityPageFixture.OwnerA,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<LearningResource>()).Should().ContainSingle(r => r.Tags!.Contains("starter"));
        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty();
        Members.Get<string?>(page, "starterError").Should().BeNull("an existing starter is kept, not refused");
    }

    private static async Task<ActivityPageFixture> CreateFixtureAsync(string targetLanguage)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .Where(p => p.Id == ActivityPageFixture.OwnerA)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.TargetLanguage, targetLanguage));
        return fixture;
    }
}
