using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UnitTests;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// Issue 570: linking and unlinking a word and a resource caught every exception and returned
/// false with nothing in the log, so a save that failed left no trace of why. The repository
/// still answers false (its callers act on that), and now logs the exception.
/// </summary>
public sealed class ResourceVocabularyLinkFailureLoggingTests : IDisposable
{
    private const string UserId = "link-failure-user";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly CollectingLoggerProvider _logs = new();
    private readonly FailingSave _failingSave = new();

    public ResourceVocabularyLinkFailureLoggingTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite(_connection)
                .AddInterceptors(_failingSave)
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));

        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", It.IsAny<string>())).Returns(UserId);
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(f => f.AppDataDirectory).Returns(Directory.GetCurrentDirectory());

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddProvider(_logs);
            builder.SetMinimumLevel(LogLevel.Debug);
        });
        services.AddSingleton(preferences.Object);
        services.AddSingleton(fileSystem.Object);
        services.AddSingleton<ISyncService>(new NoOpSyncService());
        services.AddScoped<LearningResourceRepository>();

        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile
        {
            Id = UserId,
            Name = UserId,
            NativeLanguage = "English",
            TargetLanguage = "Korean",
            PreferredSessionMinutes = 20,
            CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task AddVocabularyToResource_ASaveThatFails_IsLoggedWithItsException()
    {
        var (resourceId, wordId) = Seed(linked: false);
        _failingSave.Armed = true;

        var added = await Repository.AddVocabularyToResourceAsync(resourceId, wordId, UserId);

        added.Should().BeFalse();
        AssertTheFailureWasLogged(resourceId);
        LinkExists(resourceId, wordId).Should().BeFalse();
    }

    [Fact]
    public async Task RemoveVocabularyFromResource_ASaveThatFails_IsLoggedWithItsException()
    {
        var (resourceId, wordId) = Seed(linked: true);
        _failingSave.Armed = true;

        var removed = await Repository.RemoveVocabularyFromResourceAsync(resourceId, wordId, UserId);

        removed.Should().BeFalse();
        AssertTheFailureWasLogged(resourceId);
        LinkExists(resourceId, wordId).Should().BeTrue();
    }

    [Fact]
    public async Task BulkRemoveWordsFromResource_ASaveThatFails_IsLoggedWithItsException()
    {
        var (resourceId, wordId) = Seed(linked: true);
        _failingSave.Armed = true;

        var removed = await Repository.BulkRemoveWordsFromResourceAsync(
            resourceId, new List<string> { wordId }, UserId);

        removed.Should().BeFalse();
        AssertTheFailureWasLogged(resourceId);
        LinkExists(resourceId, wordId).Should().BeTrue();
    }

    private LearningResourceRepository Repository =>
        _provider.GetRequiredService<LearningResourceRepository>();

    /// <summary>
    /// The repository's own entry, not one of Entity Framework's: at Error, carrying the
    /// exception the save threw, and naming the resource.
    /// </summary>
    private void AssertTheFailureWasLogged(string resourceId)
    {
        _logs.Entries.Should().Contain(entry =>
            entry.Category == typeof(LearningResourceRepository).FullName
            && entry.Level == LogLevel.Error
            && ReferenceEquals(entry.Exception, _failingSave.Thrown)
            && entry.Message.Contains(resourceId));
    }

    private (string ResourceId, string WordId) Seed(bool linked)
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var resource = new LearningResource
        {
            Title = "Link failure resource",
            MediaType = "Vocabulary List",
            Language = "Korean",
            UserProfileId = UserId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        var word = new VocabularyWord
        {
            UserProfileId = UserId,
            TargetLanguageTerm = "target",
            NativeLanguageTerm = "native",
            Language = "Korean",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.LearningResources.Add(resource);
        db.VocabularyWords.Add(word);
        db.SaveChanges();
        if (linked)
        {
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                ResourceId = resource.Id,
                VocabularyWordId = word.Id,
            });
            db.SaveChanges();
        }

        return (resource.Id, word.Id);
    }

    private bool LinkExists(string resourceId, string wordId)
    {
        _failingSave.Armed = false;
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return db.ResourceVocabularyMappings.AsNoTracking()
            .Any(link => link.ResourceId == resourceId && link.VocabularyWordId == wordId);
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Close();
        _connection.Dispose();
    }

    /// <summary>Fails every save while armed, as a locked or full database would.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public InvalidOperationException Thrown { get; } = new("The save was made to fail.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                throw Thrown;
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
