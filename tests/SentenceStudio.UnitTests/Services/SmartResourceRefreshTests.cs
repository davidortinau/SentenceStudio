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
/// The smart lists follow the learner's progress (issue 490). They were filled once, when they
/// were made, and never again: Daily Review went on showing the words that were due on its first
/// day after every one of them was Known, while the words that had come due since stayed out.
/// </summary>
/// <remarks>
/// Each test seeds the lists the way a profile load does
/// (<see cref="SmartResourceService.InitializeSmartResourcesAsync"/>), changes the learner's
/// progress, and loads again, as the next start of the app does. No preference names an active
/// profile, as on the server: the learner is only the ID passed in.
/// </remarks>
public sealed class SmartResourceRefreshTests : IDisposable
{
    private const string Learner = "refresh-learner-a";
    private const string OtherLearner = "refresh-learner-b";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;

    public SmartResourceRefreshTests()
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
    public async Task DailyReview_DropsWordsNowKnown_AndTakesWordsNowDue()
    {
        await SeedLearnerAsync(Learner, "lesson-a",
            Word("was-due", Learner, due: true, mastery: 0.3f),
            Word("not-due-yet", Learner, due: false, mastery: 0.3f));
        await LoadProfileAsync(Learner);
        (await ListWordsAsync(Learner, SmartResourceService.SmartResourceType_DailyReview))
            .Should().Equal(["was-due"], "the list is filled when it is made");

        // The learner practises: the first word becomes Known, the second comes due.
        await ChangeProgressAsync("was-due", progress =>
        {
            progress.MasteryScore = 1f;
            progress.ProductionInStreak = 6;
            progress.TotalAttempts = 20;
            progress.NextReviewDate = DateTime.UtcNow.AddDays(60);
        });
        await ChangeProgressAsync("not-due-yet", progress => progress.NextReviewDate = DateTime.UtcNow.AddDays(-2));

        await LoadProfileAsync(Learner);

        (await ListWordsAsync(Learner, SmartResourceService.SmartResourceType_DailyReview))
            .Should().Equal(["not-due-yet"], "Daily Review holds the words due now that the learner does not know yet");
    }

    [Fact]
    public async Task DailyReview_KeepsADueWordWithAHighScoreThatIsNotKnownYet()
    {
        // A score from recognition alone: no typed answers, so the word is still Learning.
        await SeedLearnerAsync(Learner, "lesson-a",
            Word("recognised-only", Learner, due: true, mastery: 0.9f));

        await LoadProfileAsync(Learner);

        (await ListWordsAsync(Learner, SmartResourceService.SmartResourceType_DailyReview))
            .Should().Equal(["recognised-only"], "a word that is due and not Known is reviewed, whatever its score");
    }

    [Fact]
    public async Task NewWords_LosesAWordOncePractised_ForTheLearnerNamed()
    {
        await SeedLearnerAsync(Learner, "lesson-a",
            Word("practised", Learner, due: true, mastery: 0.3f),
            Word("untouched", Learner, due: false, mastery: 0f, attempts: 0));
        await SeedLearnerAsync(OtherLearner, "lesson-b",
            Word("other-untouched", OtherLearner, due: false, mastery: 0f, attempts: 0));
        await LoadProfileAsync(Learner);
        await LoadProfileAsync(OtherLearner);
        (await ListWordsAsync(Learner, SmartResourceService.SmartResourceType_NewWords))
            .Should().Equal(["untouched"], "a practised word is not new, with no active profile in preferences either");

        await ChangeProgressAsync("untouched", progress =>
        {
            progress.TotalAttempts = 3;
            progress.MasteryScore = 0.2f;
        });
        await LoadProfileAsync(Learner);

        (await ListWordsAsync(Learner, SmartResourceService.SmartResourceType_NewWords)).Should().BeEmpty();
        (await ListWordsAsync(OtherLearner, SmartResourceService.SmartResourceType_NewWords))
            .Should().Equal(["other-untouched"], "one learner's refresh leaves the other's lists alone");
    }

    [Fact]
    public async Task ARefreshThatChangesNothing_KeepsTheSameLinks()
    {
        await SeedLearnerAsync(Learner, "lesson-a",
            Word("was-due", Learner, due: true, mastery: 0.3f));
        await LoadProfileAsync(Learner);
        var before = await LinkIdsAsync(Learner, SmartResourceService.SmartResourceType_DailyReview);

        await LoadProfileAsync(Learner);

        (await LinkIdsAsync(Learner, SmartResourceService.SmartResourceType_DailyReview))
            .Should().Equal(before, "the links sync, so an unchanged list is not written again");
        before.Should().HaveCount(1);
    }

    /// <summary>What a profile load does for the smart lists, on a device and on the server.</summary>
    private Task LoadProfileAsync(string learner) =>
        _services.GetRequiredService<SmartResourceService>().InitializeSmartResourcesAsync("Korean", learner);

    private static (VocabularyWord Word, VocabularyProgress Progress) Word(
        string id, string learner, bool due, float mastery, int attempts = 5) =>
        (new VocabularyWord
        {
            Id = id, UserProfileId = learner, TargetLanguageTerm = id, NativeLanguageTerm = "en " + id,
            Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        },
        new VocabularyProgress
        {
            Id = "progress-" + id, VocabularyWordId = id, UserId = learner, MasteryScore = mastery,
            TotalAttempts = attempts, CorrectAttempts = attempts / 2,
            NextReviewDate = attempts == 0 ? null : DateTime.UtcNow.AddDays(due ? -2 : 30),
            ReviewInterval = 1, EaseFactor = 2.5f,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });

    private async Task SeedLearnerAsync(string learner, string lessonId,
        params (VocabularyWord Word, VocabularyProgress Progress)[] words)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserProfiles.Add(new UserProfile { Id = learner, Name = "Learner", TargetLanguage = "Korean", NativeLanguage = "English" });
        db.LearningResources.Add(new LearningResource
        {
            Id = lessonId, Title = "Lesson", MediaType = "Vocabulary List", Language = "Korean",
            UserProfileId = learner, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        foreach (var (word, progress) in words)
        {
            db.VocabularyWords.Add(word);
            db.VocabularyProgresses.Add(progress);
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { ResourceId = lessonId, VocabularyWordId = word.Id });
        }
        await db.SaveChangesAsync();
    }

    private async Task ChangeProgressAsync(string wordId, Action<VocabularyProgress> change)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        change(await db.VocabularyProgresses.SingleAsync(progress => progress.VocabularyWordId == wordId));
        await db.SaveChangesAsync();
    }

    private async Task<List<string>> ListWordsAsync(string learner, string type)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ResourceVocabularyMappings
            .Where(link => db.LearningResources.Any(list => list.Id == link.ResourceId
                && list.UserProfileId == learner && list.IsSmartResource && list.SmartResourceType == type))
            .Select(link => link.VocabularyWordId)
            .OrderBy(id => id)
            .ToListAsync();
    }

    private async Task<List<string>> LinkIdsAsync(string learner, string type)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ResourceVocabularyMappings
            .Where(link => db.LearningResources.Any(list => list.Id == link.ResourceId
                && list.UserProfileId == learner && list.IsSmartResource && list.SmartResourceType == type))
            .Select(link => link.Id)
            .OrderBy(id => id)
            .ToListAsync();
    }
}
