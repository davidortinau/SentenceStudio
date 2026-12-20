using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Platform;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// Quiz and voice settings as rows on the web (docs/settings-by-language.md, "Quiz and voice"):
/// one server serves every learner, each with their own preferences in the real
/// <see cref="WebPreferencesService"/> file. The first apply for a learner moves that learner's
/// preferences into that learner's rows, once, and the preferences then follow the rows.
/// </summary>
public sealed class WebStudySettingsMoveTests : IDisposable
{
    private const string LearnerA = "web-move-learner-a";
    private const string LearnerB = "web-move-learner-b";
    private const string All = LearnerSettings.AllLanguages;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ss-web-move-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly HttpContextAccessor _http = new();
    private readonly CircuitUserStateAccessor _circuit = new();

    public WebStudySettingsMoveTests()
    {
        _connection.Open();
        using var server = Server();
        using var scope = server.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.AddRange(Learner(LearnerA, "Korean", "Korean,Spanish"), Learner(LearnerB, "Korean", null));
        db.SaveChanges();
    }

    [Fact]
    public async Task TheFirstApply_MovesEachLearnersOwnPreferencesIntoTheirOwnRows_Once()
    {
        using var server = Server();
        var quiz = server.GetRequiredService<VocabularyQuizPreferences>();
        var voices = server.GetRequiredService<SpeechVoicePreferences>();
        var settings = server.GetRequiredService<LearnerDeviceSettings>();
        // What each learner chose on the web before the settings were rows.
        SignIn(LearnerA);
        quiz.DisplayDirection = "Mixed";
        quiz.HideChoicesUntilRevealed = true;
        voices.SetVoiceForLanguage("Korean", "VoiceOfLearnerA");
        SignIn(LearnerB);
        quiz.AutoPlayVocabAudio = false;
        quiz.AutoAdvanceDuration = 4500;

        SignIn(LearnerA);
        (await settings.ApplyAsync()).Should().BeTrue();

        (await RowsAsync(server, LearnerA)).Should().Equal(
            (All, LearnerSettings.QuizChoicesHidden, "true"),
            (All, LearnerSettings.QuizDirection, "Mixed"),
            ("Korean", LearnerSettings.Voice, "VoiceOfLearnerA"));
        (await RowsAsync(server, LearnerB)).Should().BeEmpty("one learner's apply moves nothing of another's");
        quiz.DisplayDirection.Should().Be("Mixed", "the quiz reads what the learner had");
        quiz.HideChoicesUntilRevealed.Should().BeTrue();
        voices.GetVoiceForLanguage("Korean").Should().Be("VoiceOfLearnerA");

        SignIn(LearnerB);
        quiz.DisplayDirection.Should().Be("TargetToNative", "the other learner's preferences are untouched");
        (await settings.ApplyAsync()).Should().BeTrue();

        (await RowsAsync(server, LearnerB)).Should().Equal(
            (All, LearnerSettings.QuizAdvanceMs, "4500"),
            (All, LearnerSettings.QuizAutoplayWord, "false"));
        quiz.AutoPlayVocabAudio.Should().BeFalse();
        quiz.HideChoicesUntilRevealed.Should().BeFalse();
        (await RowsAsync(server, LearnerA)).Should().HaveCount(3);

        // A server restart: new services over the same preferences file. Nothing moves again, so a
        // preference that no longer matches its row is put back, not turned into a row.
        using var restarted = Server();
        var quizAfter = restarted.GetRequiredService<VocabularyQuizPreferences>();
        SignIn(LearnerA);
        quizAfter.UsePhotoPrompt = true;
        (await restarted.GetRequiredService<LearnerDeviceSettings>().ApplyAsync()).Should().BeTrue();

        (await RowsAsync(restarted, LearnerA)).Should().HaveCount(3);
        quizAfter.UsePhotoPrompt.Should().BeFalse();
        quizAfter.DisplayDirection.Should().Be("Mixed");
    }

    [Fact]
    public async Task AChangeInSettings_IsTheSignedInLearnersRow_AndOnlyTheirQuizReadsIt()
    {
        using var server = Server();
        var quiz = server.GetRequiredService<VocabularyQuizPreferences>();
        var settings = server.GetRequiredService<LearnerDeviceSettings>();

        // The Blazor circuit pass: no HttpContext, the learner comes from the circuit snapshot.
        _circuit.Current = new CircuitUserState("user-a", LearnerA);
        (await settings.SetAsync("Korean", LearnerSettings.QuizDirection, "NativeToTarget")).Should().BeTrue();
        (await settings.SetAsync(null, LearnerSettings.QuizChoicesHidden, LearnerSettings.Yes)).Should().BeTrue();
        (await settings.SetAsync("Spanish", LearnerSettings.QuizChoicesHidden, LearnerSettings.No)).Should().BeTrue();

        (await RowsAsync(server, LearnerA)).Should().Equal(
            (All, LearnerSettings.QuizChoicesHidden, "true"),
            ("Korean", LearnerSettings.QuizDirection, "NativeToTarget"),
            ("Spanish", LearnerSettings.QuizChoicesHidden, "false"));
        quiz.DisplayDirection.Should().Be("NativeToTarget", "Korean is the language this learner studies");
        quiz.HideChoicesUntilRevealed.Should().BeTrue("Spanish's own value is not Korean's");

        _circuit.Current = new CircuitUserState("user-b", LearnerB);
        (await settings.ApplyAsync()).Should().BeTrue();
        quiz.DisplayDirection.Should().Be("TargetToNative");
        quiz.HideChoicesUntilRevealed.Should().BeFalse();
        (await RowsAsync(server, LearnerB)).Should().BeEmpty();
    }

    [Fact]
    public async Task WithNoSignedInLearner_NothingIsAppliedMovedOrStored()
    {
        using var server = Server();
        var quiz = server.GetRequiredService<VocabularyQuizPreferences>();
        var settings = server.GetRequiredService<LearnerDeviceSettings>();
        SignIn(LearnerA);
        quiz.DisplayDirection = "Mixed";

        SignOut();
        (await settings.ApplyAsync()).Should().BeFalse();
        (await settings.SetAsync(null, LearnerSettings.QuizDirection, "NativeToTarget")).Should().BeFalse();
        (await settings.SetVoiceAsync("Korean", "SomeVoice")).Should().BeFalse();

        (await RowsAsync(server, LearnerA)).Should().BeEmpty();
        (await RowsAsync(server, LearnerB)).Should().BeEmpty();
        SignIn(LearnerA);
        quiz.DisplayDirection.Should().Be("Mixed", "the learner's preferences are as they left them");
    }

    // One server: the real web preferences over this test's file, real repositories on SQLite.
    private ServiceProvider Server()
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IPreferencesService>(new WebPreferencesService(
            Path.Combine(_directory, "prefs.json"), _http, _circuit, NullLogger<WebPreferencesService>.Instance));
        services.AddSingleton<UserProfileRepository>();
        SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
        services.AddScoped<LearnerDeviceSettings>();
        return services.BuildServiceProvider();
    }

    private static async Task<List<(string Language, string Name, string? Value)>> RowsAsync(ServiceProvider server, string owner)
    {
        using var scope = server.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearnerSettings.AsNoTracking().Where(row => row.UserProfileId == owner).ToListAsync();
        return rows.Select(row => (row.Language, row.Name, row.Value))
            .OrderBy(row => row.Language, StringComparer.Ordinal).ThenBy(row => row.Name, StringComparer.Ordinal).ToList();
    }

    private static UserProfile Learner(string id, string target, string? targets) => new()
    {
        Id = id, Name = id, Email = id + "@example.invalid", NativeLanguage = "English",
        TargetLanguage = target, TargetLanguages = targets, DisplayLanguage = "English",
        PreferredSessionMinutes = 20, CreatedAt = DateTime.UtcNow,
    };

    private void SignIn(string profileId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "user-" + profileId), new Claim(AuthClaimTypes.UserProfileId, profileId)],
            authenticationType: "Test");
        _http.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        _circuit.Current = null;
    }

    private void SignOut()
    {
        _http.HttpContext = new DefaultHttpContext();
        _circuit.Current = null;
    }

    public void Dispose()
    {
        _http.HttpContext = null;
        _circuit.Current = null;
        _connection.Dispose();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
