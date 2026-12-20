using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.AppLib.Tests.Services;

/// <summary>
/// Issue 428: a resource saved with a transcript and no language threw NullReferenceException
/// in shadowing (the transcript extractor lower-cases the language it is given), and the
/// shared page showed its load-error toast instead of sentences. The real service, the real
/// repositories on SQLite and the real extractor: the sentences come from the transcript, and
/// the language is the profile's, or Korean when no profile row is there.
/// The extractor reads the language only to choose which short greetings it leaves out, so
/// the greeting that is kept and the one that is dropped say which language it was given.
/// </summary>
public sealed class ShadowingTranscriptWithoutLanguageTests : IDisposable
{
    private const string Owner = "owner-profile-id";
    private const string ResourceId = "resource-without-language";

    private const string First = "저는 매일 아침에 공원에서 친구와 함께 운동을 합니다.";
    private const string Second = "주말에는 가족과 함께 시장에 가서 맛있는 음식을 먹었습니다.";
    // Under twenty characters and holding a greeting: left out for that greeting's language only.
    private const string KoreanGreeting = "안녕하세요 여러분 반갑습니다.";
    private const string EnglishGreeting = "Hi there my friend.";
    private static readonly string Transcript = string.Join(' ', First, KoreanGreeting, Second, EnglishGreeting);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;

    public ShadowingTranscriptWithoutLanguageTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", It.IsAny<string>())).Returns(Owner);
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(f => f.AppDataDirectory).Returns(Path.GetTempPath());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton(preferences.Object);
        services.AddSingleton(fileSystem.Object);
        // The transcript mode uses no AI and no speech: a call to any of these fails the test.
        services.AddSingleton(new Mock<IConnectivityService>(MockBehavior.Strict).Object);
        services.AddSingleton(new Mock<ISpeechApiClient>(MockBehavior.Strict).Object);
        services.AddSingleton(new Mock<ITimestampedSpeechApiClient>(MockBehavior.Strict).Object);
        services.AddSingleton<AiService>();
        services.AddSingleton<ElevenLabsSpeechService>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<SkillProfileRepository>();
        services.AddSingleton<UserProfileRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
        services.AddSingleton<VocabularyLearningContextRepository>();
        services.AddSingleton<VocabularyProgressService>();
        // The app registers the interface the same way (CoreServiceExtensions); ShadowingService takes it.
        services.AddSingleton<IVocabularyProgressService>(sp => sp.GetRequiredService<VocabularyProgressService>());
        services.AddSingleton<TranscriptSentenceExtractor>();
        services.AddSingleton<ShadowingService>();
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task ATranscriptWithoutALanguage_GivesItsSentences_ReadInTheProfilesLanguage()
    {
        Seed(profileTargetLanguage: "English");

        var sentences = await Shadowing().GetOrGenerateSentencesAsync(ResourceId, count: 10);

        sentences.Select(s => s.TargetLanguageText).Should().BeEquivalentTo([First, Second, KoreanGreeting]);
        sentences.Should().OnlyContain(s => s.NativeLanguageText == null && s.PronunciationNotes == null);
    }

    [Fact]
    public async Task ATranscriptWithoutALanguage_AndNoProfileRow_IsReadAsKorean()
    {
        Seed(profileTargetLanguage: null);

        var sentences = await Shadowing().GetOrGenerateSentencesAsync(ResourceId, count: 10);

        sentences.Select(s => s.TargetLanguageText).Should().BeEquivalentTo([First, Second, EnglishGreeting]);
        sentences.Should().OnlyContain(s => s.NativeLanguageText == null && s.PronunciationNotes == null);
    }

    [Fact]
    public async Task ATranscriptWithoutALanguage_GivesTheNumberOfSentencesAsked()
    {
        Seed(profileTargetLanguage: "English");

        var sentences = await Shadowing().GetOrGenerateSentencesAsync(ResourceId, count: 2);

        sentences.Should().HaveCount(2).And.OnlyHaveUniqueItems(s => s.TargetLanguageText);
        sentences.Select(s => s.TargetLanguageText).Should().BeSubsetOf([First, Second, KoreanGreeting]);
        sentences.Should().OnlyContain(s => s.NativeLanguageText == null && s.PronunciationNotes == null);
    }

    private ShadowingService Shadowing() => _provider.GetRequiredService<ShadowingService>();

    /// <summary>
    /// The owner's resource, with a transcript and no language. With no target language given,
    /// no profile row is saved: the active profile id still names the owner, as on a device
    /// whose profile row has not arrived.
    /// </summary>
    private void Seed(string? profileTargetLanguage)
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (profileTargetLanguage is not null)
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = Owner, Name = "Learner", TargetLanguage = profileTargetLanguage, CreatedAt = DateTime.UtcNow
            });
        }
        db.LearningResources.Add(new LearningResource
        {
            Id = ResourceId,
            UserProfileId = Owner,
            Title = "A transcript without a language",
            Transcript = Transcript,
            Language = null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        db.SaveChanges();
    }
}
