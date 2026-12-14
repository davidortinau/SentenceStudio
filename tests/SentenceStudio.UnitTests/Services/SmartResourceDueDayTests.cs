using Xunit;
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
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// A word is due on the local day its review date falls (issue 504). The due cutoff was the
/// instant that opened the learner's day, so a word answered at 3 PM with a one-day interval
/// (review date: tomorrow 3 PM) was not in tomorrow's review and first showed the day after.
/// </summary>
public sealed class SmartResourceDueDayTests : IDisposable
{
    private const string Learner = "due-day-learner";
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    // 2026-10-31 09:00 CDT (UTC-5): the learner's local today is 31 October.
    private static readonly DateTime Now = new(2026, 10, 31, 14, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;

    public SmartResourceDueDayTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton(Mock.Of<IPreferencesService>());
        services.AddSingleton<ISyncService>(new NoOpSyncService());
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(f => f.AppDataDirectory).Returns(Directory.GetCurrentDirectory());
        services.AddSingleton(fileSystem.Object);
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<SmartResourceService>();
        services.AddScoped<IPlanDateContext>(_ => new PlanDateContext(Chicago, () => Now));
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug));

        _services = services.BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task DailyReview_HoldsAWordDueLaterToday_AndNotOneDueTomorrow()
    {
        // 3 PM CDT today, and 3 PM CDT tomorrow.
        var laterToday = new DateTime(2026, 10, 31, 20, 0, 0, DateTimeKind.Utc);
        var tomorrow = new DateTime(2026, 11, 1, 21, 0, 0, DateTimeKind.Utc); // after the clocks go back
        await SeedAsync(("later-today", laterToday), ("tomorrow", tomorrow));

        await _services.GetRequiredService<SmartResourceService>()
            .InitializeSmartResourcesAsync("Korean", Learner);

        (await DailyReviewWordsAsync()).Should().Equal(["later-today"]);
    }

    [Fact]
    public async Task DueQuery_ForTodaysCutoff_ReturnsAWordDueLaterToday_AndNotOneDueTomorrow()
    {
        await SeedAsync(
            ("later-today", new DateTime(2026, 10, 31, 20, 0, 0, DateTimeKind.Utc)),
            ("tomorrow", new DateTime(2026, 11, 1, 21, 0, 0, DateTimeKind.Utc)));

        using var scope = _services.CreateScope();
        var cutoff = scope.ServiceProvider.GetRequiredService<IPlanDateContext>().DueCutoffUtc();
        var due = await _services.GetRequiredService<VocabularyProgressRepository>()
            .GetDueVocabularyAsync(cutoff, Learner);

        due.Select(p => p.VocabularyWordId).Should().Equal(["later-today"]);
    }

    private async Task SeedAsync(params (string Id, DateTime NextReview)[] words)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserProfiles.Add(new UserProfile { Id = Learner, Name = "Learner", TargetLanguage = "Korean", NativeLanguage = "English" });
        db.LearningResources.Add(new LearningResource
        {
            Id = "lesson", Title = "Lesson", MediaType = "Vocabulary List", Language = "Korean",
            UserProfileId = Learner, CreatedAt = Now, UpdatedAt = Now
        });
        foreach (var (id, nextReview) in words)
        {
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = id, UserProfileId = Learner, TargetLanguageTerm = id, NativeLanguageTerm = "en " + id,
                Language = "Korean", CreatedAt = Now, UpdatedAt = Now
            });
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "progress-" + id, VocabularyWordId = id, UserId = Learner, MasteryScore = 0.3f,
                TotalAttempts = 3, CorrectAttempts = 1, NextReviewDate = nextReview,
                ReviewInterval = 1, EaseFactor = 2.5f, CreatedAt = Now, UpdatedAt = Now
            });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { ResourceId = "lesson", VocabularyWordId = id });
        }
        await db.SaveChangesAsync();
    }

    private async Task<List<string>> DailyReviewWordsAsync()
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ResourceVocabularyMappings
            .Where(link => db.LearningResources.Any(list => list.Id == link.ResourceId
                && list.UserProfileId == Learner && list.IsSmartResource
                && list.SmartResourceType == SmartResourceService.SmartResourceType_DailyReview))
            .Select(link => link.VocabularyWordId)
            .OrderBy(id => id)
            .ToListAsync();
    }
}
