using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using SentenceStudio.UI.Tests.Activities;
using IndexPage = SentenceStudio.WebUI.Pages.Index;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The dashboard's Quick Start on the real page, repositories and scratch SQLite (issue 809):
/// Korean gets the vetted pack; a learner whose target language has no vetted set gets the AI's
/// words in that language, never Korean words tagged with their own language.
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
    public async Task CreateStarter_ForALanguageWithoutAVettedSet_WhenTheAiAnswersNothing_SavesNothingAndSaysSo(string language)
    {
        await using var fixture = await CreateFixtureAsync(language);
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty("no word of another language is saved as the learner's");
        (await fixture.RowsAsync<SkillProfile>()).Should().BeEmpty();
        (await fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
        Members.Get<string?>(page, "starterError").Should().Be(Text["Dashboard_StarterCreateFailed"]);
        Members.Get<bool>(page, "isNewUser").Should().BeTrue("the learner stays on Welcome");
    }

    [Theory]
    [InlineData("Spanish", "hola")]
    [InlineData("French", "bonjour")]
    public async Task CreateStarter_ForALanguageWithoutAVettedSet_SavesTheAiWordsInThatLanguage(string language, string word)
    {
        await using var fixture = await CreateFixtureAsync(language);
        fixture.Ai.Respond = type => type == typeof(string) ? $"{word}, hello\nagua, water" : null;
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        var words = await fixture.RowsAsync<VocabularyWord>();
        words.Select(w => w.TargetLanguageTerm).Should().BeEquivalentTo([word, "agua"]);
        words.Should().OnlyContain(w => w.Language == language && w.UserProfileId == ActivityPageFixture.OwnerA);
        words.Select(w => w.TargetLanguageTerm).Should().NotIntersectWith(OriginalKoreanWords);
        (await fixture.RowsAsync<LearningResource>()).Should().ContainSingle(r => r.Language == language && r.Tags!.Contains("starter"));
        (await fixture.RowsAsync<SkillProfile>()).Should().ContainSingle(s => s.Title == $"{language} Basics");
        Members.Get<string?>(page, "starterError").Should().BeNull();
    }

    [Theory]
    [InlineData("Spanish")]
    [InlineData("French")]
    public async Task Welcome_ForALanguageWithoutAVettedSet_OffersQuickStartWithTheNeutralText(string language)
    {
        await using var fixture = await CreateFixtureAsync(language);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().NotContain(Text["Dashboard_QuickStartDescription"], "that text names the Korean pack");
        text.Should().Contain(Text["Dashboard_QuickStart"]);
        text.Should().Contain(Text["NativeDashboard_QuickStartDescription"]);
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
    public async Task CreateStarter_WhenTheResourceCannotBeSaved_LeavesNoWordsAndWelcomeComesBack()
    {
        var sync = new RecordingSync();
        await using var fixture = await CreateFixtureAsync("Korean", sync);
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_resource BEFORE INSERT ON LearningResource " +
                "BEGIN SELECT RAISE(ABORT, 'resource save refused'); END;");
        }

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty("a failed save leaves none of the twenty words behind");
        (await fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
        Members.Get<string?>(page, "starterError").Should().Be(Text["Dashboard_StarterGenericError"]);
        (await fixture.RowsAsync<SkillProfile>()).Should().BeEmpty("the skill follows the pack, so a failed pack leaves the start view");
        // The page's own sync on Welcome sees nothing; no request follows a pack.
        sync.Requests.Should().OnlyContain(counts => counts.Resources == 0 && counts.Words == 0 && counts.Links == 0, "a rolled-back creation has nothing to sync");

        var (_, reloaded) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<bool>(reloaded, "isNewUser").Should().BeTrue("Welcome shows again after a reload");
    }

    [Fact]
    public async Task CreateStarter_ForKorean_RequestsASyncOnlyOnceTheResourceWordsAndLinksAreSaved()
    {
        var sync = new RecordingSync();
        await using var fixture = await CreateFixtureAsync("Korean", sync);
        sync.Snapshot = () =>
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return (db.LearningResources.Count(), db.VocabularyWords.Count(), db.ResourceVocabularyMappings.Count());
        };
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        // The page's own sync on Welcome sees nothing; the pack asks for its sync once saved, and
        // the skill saved after it for its own.
        sync.Requests.Should().Contain((1, 20, 20), "the pack reaches the other clients without waiting for an unrelated sync");
        sync.Requests.Should().OnlyContain(counts => counts.Words == 0 && counts.Resources == 0 || counts.Words == 20 && counts.Resources == 1 && counts.Links == 20,
            "no sync sees a partly saved pack");
    }

    [Fact]
    public async Task CreateStarter_WhenTheSyncRequestFails_StillShowsTheSavedPack()
    {
        var sync = new RecordingSync { Failure = new InvalidOperationException("sync unreachable") };
        await using var fixture = await CreateFixtureAsync("Korean", sync);
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<LearningResource>()).Should().ContainSingle();
        (await fixture.RowsAsync<VocabularyWord>()).Should().HaveCount(20);
        Members.Get<string?>(page, "starterError").Should().BeNull("the committed save is not reported as failed");
        Members.Get<bool>(page, "isNewUser").Should().BeFalse();
    }

    [Fact]
    public async Task CreateStarter_WhenAnotherTabMadeThePackMeanwhile_ShowsTheInitializedDashboard()
    {
        var progress = DispatchProxy.Create<IProgressService, RecordingProgress>();
        await using var fixture = await CreateFixtureAsync("German", progress: progress);
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        // The page's first starter check has passed; the AI is asked between it and the pack's
        // save, which is where another tab's starter pack lands.
        fixture.Ai.Respond = type =>
        {
            using var scope = fixture.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRaw(
                "INSERT INTO LearningResource (Id, Title, MediaType, Language, Tags, UserProfileId, CreatedAt, UpdatedAt, IsSmartResource) " +
                "VALUES ('other-tab-starter', 'German Starter Pack', 'Vocabulary List', 'German', 'starter,beginner,german', '" +
                ActivityPageFixture.OwnerA + "', '2026-12-14 00:00:00', '2026-12-14 00:00:00', 0);");
            return type == typeof(string) ? "Hallo, Hello" : null;
        };

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<LearningResource>()).Should().ContainSingle(r => r.Tags!.Contains("starter"), "no second pack");
        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty();
        Members.Get<bool>(page, "isNewUser").Should().BeFalse();
        Members.Get<string?>(page, "starterError").Should().BeNull("the learner is shown the dashboard, not a notice that Welcome would hide");
        var calls = ((RecordingProgress)(object)progress).Calls;
        calls.Should().Contain(nameof(IProgressService.GetVocabSummaryAsync),
            "the dashboard is initialized as it is for a starter found at the first check");
        calls.Should().Contain(nameof(IProgressService.GetCachedPlanAsync));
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

    private static async Task<ActivityPageFixture> CreateFixtureAsync(
        string targetLanguage, ISyncService? sync = null, IProgressService? progress = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            if (sync is not null)
                services.AddSingleton(sync);
            if (progress is not null)
                services.AddSingleton(progress);
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .Where(p => p.Id == ActivityPageFixture.OwnerA)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.TargetLanguage, targetLanguage));
        return fixture;
    }

    /// <summary>Records each sync request with the rows that existed when it was made.</summary>
    private sealed class RecordingSync : ISyncService
    {
        public List<(int Resources, int Words, int Links)> Requests { get; } = [];
        public Func<(int Resources, int Words, int Links)>? Snapshot { get; set; }
        public Exception? Failure { get; init; }
        public bool IsInitialSyncInProgress => false;
        public event Action? InitialSyncCompleted { add { } remove { } }
        public Task InitializeDatabaseAsync() => Task.CompletedTask;
        public void BeginInitialSync() { }

        public Task TriggerSyncAsync()
        {
            Requests.Add(Snapshot?.Invoke() ?? default);
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
    }

    /// <summary>Answers the dashboard's progress reads with empty results and remembers which were made.</summary>
    public class RecordingProgress : DispatchProxy
    {
        // Its own: other classes use this stand-in at the same time.
        public List<string> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            var type = targetMethod.ReturnType;
            if (type == typeof(Task))
                return Task.CompletedTask;
            var result = type.GetGenericArguments()[0];
            var value = result.IsValueType || result.GetConstructor(Type.EmptyTypes) is null
                ? (result.IsValueType ? Activator.CreateInstance(result) : null)
                : Activator.CreateInstance(result);
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(result).Invoke(null, [value]);
        }
    }
}
