using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>
/// A learner whose only resources are smart resources holding words they have not seen, with
/// nothing due, gets a vocabulary-only plan: the builder returns a skeleton with no primary
/// resource. The legacy facade used to dereference that missing resource, log the failure and
/// return null, and ProgressService then stored an empty plan. These tests run the real
/// builder, the real facade and the real ProgressService on isolated SQLite.
/// </summary>
public sealed class VocabularyOnlyPlanThroughLegacyFacadeTests : IDisposable
{
    private const string User = "vocab-only-facade-user";
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly List<string> _wordIds = new();

    public VocabularyOnlyPlanThroughLegacyFacadeTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", It.IsAny<string>())).Returns(User);
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(f => f.AppDataDirectory).Returns(Directory.GetCurrentDirectory());

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opt =>
            opt.UseSqlite(_connection)
               .ConfigureWarnings(w =>
                   w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
        services.AddSingleton(preferences.Object);
        services.AddSingleton(fileSystem.Object);
        services.AddSingleton<ISyncService>(new NoOpSyncService());
        services.AddSingleton(new Mock<IChatClient>().Object);
        services.AddScoped<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc));
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug));

        services.AddScoped<UserProfileRepository>();
        services.AddScoped<LearningResourceRepository>();
        services.AddScoped<SkillProfileRepository>();
        services.AddScoped<UserActivityRepository>();
        services.AddScoped<VocabularyProgressRepository>();
        services.AddScoped<VocabularyLearningContextRepository>();
        services.AddScoped<VocabularyProgressService>();
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped<DeterministicPlanBuilder>();
        services.AddScoped<ILlmPlanGenerationService, LlmPlanGenerationService>();
        services.AddScoped<ProgressService>();

        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile
        {
            Id = User,
            Name = "Vocabulary Only User",
            NativeLanguage = "English",
            TargetLanguage = "Korean",
            PreferredSessionMinutes = 30,
            CreatedAt = DateTime.UtcNow,
        });

        // Only a smart resource: the planner never selects those as the primary resource.
        db.LearningResources.Add(new LearningResource
        {
            Id = "vocab-only-smart-resource",
            Title = "New Words",
            MediaType = "Smart Vocabulary List",
            IsSmartResource = true,
            SmartResourceType = SmartResourceService.SmartResourceType_NewWords,
            Language = "Korean",
            UserProfileId = User,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        for (var i = 0; i < 6; i++)
        {
            var id = $"vocab-only-word-{i:00}";
            _wordIds.Add(id);
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = id,
                UserProfileId = User,
                TargetLanguageTerm = $"단어{i}",
                NativeLanguageTerm = $"word{i}",
                Language = "Korean",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = $"vocab-only-mapping-{i:00}",
                ResourceId = "vocab-only-smart-resource",
                VocabularyWordId = id,
            });
        }
        db.SaveChanges();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Facade_ReturnsTheBootstrapVocabularyActivityAndFocusWords()
    {
        using var scope = _provider.CreateScope();
        var facade = scope.ServiceProvider.GetRequiredService<ILlmPlanGenerationService>();

        var response = await facade.GeneratePlanAsync();

        response.Should().NotBeNull("a vocabulary-only skeleton is a plan, not a failure");
        response!.Activities.Should().ContainSingle(a => a.ActivityType == "VocabularyReview");
        response.FocusVocabularyIds.Should().BeEquivalentTo(_wordIds);
        response.Narrative.Should().NotBeNull();
    }

    [Fact]
    public async Task ProgressService_PersistsAndReloadsTheVocabularyOnlyPlan()
    {
        using (var scope = _provider.CreateScope())
        {
            var generated = await scope.ServiceProvider.GetRequiredService<ProgressService>().GenerateTodaysPlanAsync();

            generated.Items.Should().ContainSingle(i => i.ActivityType == PlanActivityType.VocabularyReview);
            generated.FocusVocabularyIds.Should().BeEquivalentTo(_wordIds);
        }

        using (var verify = _provider.CreateScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rows = await db.DailyPlanCompletions.Where(c => c.UserProfileId == User).ToListAsync();
            rows.Should().ContainSingle(r => r.ActivityType == PlanActivityType.VocabularyReview.ToString());
        }

        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        using var reload = _provider.CreateScope();
        var reloaded = await reload.ServiceProvider.GetRequiredService<ProgressService>().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reloaded.Should().NotBeNull();
        reloaded!.Items.Should().ContainSingle(i => i.ActivityType == PlanActivityType.VocabularyReview);
        reloaded.FocusVocabularyIds.Should().BeEquivalentTo(_wordIds);
    }
}
