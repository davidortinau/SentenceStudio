using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>
/// Issue 504: the fallback plan counts the words due by the end of the learner's local day. Its
/// card launches the quiz, which filters by the current instant when it gets no focus words, so
/// the card has to name the words it counted or the quiz opens with nothing to practise.
/// </summary>
public sealed class FallbackPlanDueDayTests : IDisposable
{
    private const string Learner = "fallback-due-day-learner";
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    // 2026-10-31 09:00 CDT (UTC-5).
    private static readonly DateTime Now = new(2026, 10, 31, 14, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly ThrowingLlm _llm = new();

    public FallbackPlanDueDayTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", It.IsAny<string>())).Returns(Learner);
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
        services.AddSingleton(_llm);
        services.AddSingleton<ILlmPlanGenerationService>(_llm);
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug));
        services.AddScoped<IPlanDateContext>(_ => new PlanDateContext(Chicago, () => Now));
        services.AddScoped<UserProfileRepository>();
        services.AddScoped<LearningResourceRepository>();
        services.AddScoped<SkillProfileRepository>();
        services.AddScoped<UserActivityRepository>();
        services.AddScoped<VocabularyProgressRepository>();
        services.AddScoped<VocabularyLearningContextRepository>();
        services.AddScoped<VocabularyProgressService>();
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped<ProgressService>();
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile
        {
            Id = Learner, Name = "Learner", NativeLanguage = "English", TargetLanguage = "Korean",
            PreferredSessionMinutes = 30, CreatedAt = Now
        });
        db.LearningResources.Add(new LearningResource { Id = "lesson", Title = "Lesson", UserProfileId = Learner });
        // Five words due 3 PM today, one due 3 PM tomorrow.
        for (var i = 0; i < 5; i++)
            AddWord(db, $"later-today-{i}", new DateTime(2026, 10, 31, 20, 0, 0, DateTimeKind.Utc));
        AddWord(db, "tomorrow", new DateTime(2026, 11, 1, 21, 0, 0, DateTimeKind.Utc));
        db.SaveChanges();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task FallbackReviewCard_NamesTheWordsDueLaterToday_AndNotTomorrows()
    {
        _llm.ThrowOnNextCall = true;

        using var scope = _provider.CreateScope();
        var plan = await scope.ServiceProvider.GetRequiredService<ProgressService>().GenerateTodaysPlanAsync();

        var card = plan.Items.Should().ContainSingle(i => i.ActivityType == PlanActivityType.VocabularyReview).Which;
        card.VocabDueCount.Should().Be(5);
        // Index.razor puts these on the quiz's launch link; the quiz then practises exactly them.
        card.FocusVocabularyIds.Should().BeEquivalentTo(
            Enumerable.Range(0, 5).Select(i => $"later-today-{i}"));
    }

    private static void AddWord(ApplicationDbContext db, string id, DateTime nextReview)
    {
        db.VocabularyWords.Add(new VocabularyWord
        {
            Id = id, UserProfileId = Learner, TargetLanguageTerm = id, NativeLanguageTerm = "en " + id, Language = "Korean"
        });
        db.VocabularyProgresses.Add(new VocabularyProgress
        {
            Id = "progress-" + id, VocabularyWordId = id, UserId = Learner, MasteryScore = 0.3f,
            TotalAttempts = 3, CorrectAttempts = 1, NextReviewDate = nextReview, ReviewInterval = 1, EaseFactor = 2.5f
        });
        db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
        {
            Id = "map-" + id, ResourceId = "lesson", VocabularyWordId = id
        });
    }

    private sealed class ThrowingLlm : ILlmPlanGenerationService
    {
        public bool ThrowOnNextCall { get; set; }

        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default)
        {
            ThrowOnNextCall = false;
            throw new InvalidOperationException("Simulated LLM failure for the fallback path");
        }
    }
}
