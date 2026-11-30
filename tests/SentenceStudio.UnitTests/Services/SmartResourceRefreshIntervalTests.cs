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
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// The profile load refills the smart lists again once its interval has passed (issue 490). The
/// guard used to be once per process: a server that stays up for days left Daily Review holding
/// the words of the day it started. This goes through
/// <see cref="UserProfileRepository.EnsureSmartResourcesAsync"/>, as a profile load does, with a
/// clock the test moves.
/// </summary>
public sealed class SmartResourceRefreshIntervalTests : IDisposable
{
    // The guard's record is static, so this learner belongs to this test alone.
    private const string Learner = "refresh-interval-learner";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;
    private readonly MovableClock _clock = new(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));

    public SmartResourceRefreshIntervalTests()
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
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<UserProfileRepository>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<SmartResourceService>();
        services.AddScoped<SentenceStudio.Services.Plans.IPlanDateContext>(
            _ => new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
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
    public async Task AProfileLoad_RefillsDailyReviewAgain_OnlyOnceTheIntervalHasPassed()
    {
        var profile = new UserProfile { Id = Learner, Name = "Learner", TargetLanguage = "Korean", NativeLanguage = "English" };
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Add(profile);
            db.LearningResources.Add(new LearningResource
            {
                Id = "interval-lesson", Title = "Lesson", MediaType = "Vocabulary List", Language = "Korean",
                UserProfileId = Learner, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            foreach (var (id, reviewInDays) in new[] { ("interval-was-due", -2), ("interval-not-due-yet", 30) })
            {
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = id, UserProfileId = Learner, TargetLanguageTerm = id, NativeLanguageTerm = "en " + id,
                    Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    Id = "progress-" + id, VocabularyWordId = id, UserId = Learner, MasteryScore = 0.3f,
                    TotalAttempts = 5, CorrectAttempts = 2,
                    NextReviewDate = DateTime.UtcNow.AddDays(reviewInDays),
                    ReviewInterval = 1, EaseFactor = 2.5f,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { ResourceId = "interval-lesson", VocabularyWordId = id });
            }
            await db.SaveChangesAsync();
        }
        var profiles = _services.GetRequiredService<UserProfileRepository>();

        await profiles.EnsureSmartResourcesAsync(profile);
        (await DailyReviewWordsAsync()).Should().Equal(["interval-was-due"], "the list is filled when it is made");

        // The learner practises: the first word becomes Known, the second comes due.
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var known = await db.VocabularyProgresses.SingleAsync(p => p.VocabularyWordId == "interval-was-due");
            known.MasteryScore = 1f;
            known.ProductionInStreak = 6;
            known.TotalAttempts = 20;
            known.NextReviewDate = DateTime.UtcNow.AddDays(60);
            var due = await db.VocabularyProgresses.SingleAsync(p => p.VocabularyWordId == "interval-not-due-yet");
            due.NextReviewDate = DateTime.UtcNow.AddDays(-2);
            await db.SaveChangesAsync();
        }

        _clock.Advance(TimeSpan.FromMinutes(14));
        await profiles.EnsureSmartResourcesAsync(profile);
        (await DailyReviewWordsAsync()).Should().Equal(["interval-was-due"],
            "inside the interval a profile load does not refill the lists");

        _clock.Advance(TimeSpan.FromMinutes(1));
        await profiles.EnsureSmartResourcesAsync(profile);
        (await DailyReviewWordsAsync()).Should().Equal(["interval-not-due-yet"],
            "at the interval the next profile load brings Daily Review up to date");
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

    private sealed class MovableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
