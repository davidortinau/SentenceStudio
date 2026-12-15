using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Services;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// The web quiz's Hide answer choices setting through the real singleton
/// <see cref="WebPreferencesService"/> and its file: one server serves every learner, so one
/// learner's choice must not change another's quiz (issue 791) or word editor (issue 782).
/// </summary>
public sealed class WebPreferencesLearnerScopeTests : IDisposable
{
    private const string LearnerA = "prefs-scope-learner-a";
    private const string LearnerB = "prefs-scope-learner-b";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ss-prefs-scope-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly HttpContextAccessor _http = new();
    private readonly CircuitUserStateAccessor _circuit = new();

    public WebPreferencesLearnerScopeTests()
    {
        _path = Path.Combine(_directory, "prefs.json");
    }

    [Fact]
    public void HideChoices_IsKeptPerLearner_AndSurvivesReload()
    {
        var prefs = Quiz(Adapter());

        SignIn(LearnerA);
        prefs.HideChoicesUntilRevealed = true;

        SignIn(LearnerB);
        Assert.False(prefs.HideChoicesUntilRevealed);
        prefs.HideChoicesUntilRevealed = false;

        SignIn(LearnerA);
        Assert.True(prefs.HideChoicesUntilRevealed);

        // A new adapter over the same file is a server restart.
        var reloaded = Quiz(Adapter());
        SignIn(LearnerA);
        Assert.True(reloaded.HideChoicesUntilRevealed);
        SignIn(LearnerB);
        Assert.False(reloaded.HideChoicesUntilRevealed);
    }

    [Fact]
    public void HideChoices_WithNoLearner_IsNotSaved_AndReadsAsOff()
    {
        var log = new RecordingLogger();
        var prefs = Quiz(new WebPreferencesService(_path, _http, _circuit, log));

        SignIn(LearnerA);
        prefs.HideChoicesUntilRevealed = true;

        SignOut();
        prefs.HideChoicesUntilRevealed = true;
        Assert.False(prefs.HideChoicesUntilRevealed);
        Assert.Contains(log.Warnings, w => w.StartsWith("WebPreferencesService.Set(", StringComparison.Ordinal));
        Assert.Contains(log.Warnings, w => w.StartsWith("WebPreferencesService.Get(", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Warnings, w => w.Contains(LearnerA, StringComparison.Ordinal));

        SignIn(LearnerB);
        Assert.False(prefs.HideChoicesUntilRevealed);
        SignIn(LearnerA);
        Assert.True(prefs.HideChoicesUntilRevealed);
    }

    // The Blazor circuit pass: no HttpContext, the learner comes from the circuit snapshot.
    [Fact]
    public void HideChoices_OnTheCircuit_IsKeptPerLearner()
    {
        var prefs = Quiz(Adapter());

        _circuit.Current = new CircuitUserState("user-a", LearnerA);
        prefs.HideChoicesUntilRevealed = true;

        _circuit.Current = new CircuitUserState("user-b", LearnerB);
        Assert.False(prefs.HideChoicesUntilRevealed);

        _circuit.Current = new CircuitUserState("user-a", LearnerA);
        Assert.True(prefs.HideChoicesUntilRevealed);
    }

    [Fact]
    public void HideReferenceTranslations_IsKeptPerLearner_AndSurvivesReload()
    {
        var prefs = Quiz(Adapter());

        SignIn(LearnerA);
        prefs.HideReferenceTranslationsUntilTapped = true;

        SignIn(LearnerB);
        Assert.False(prefs.HideReferenceTranslationsUntilTapped);
        prefs.HideReferenceTranslationsUntilTapped = false;

        SignIn(LearnerA);
        Assert.True(prefs.HideReferenceTranslationsUntilTapped);

        var reloaded = Quiz(Adapter());
        SignIn(LearnerA);
        Assert.True(reloaded.HideReferenceTranslationsUntilTapped);
        SignIn(LearnerB);
        Assert.False(reloaded.HideReferenceTranslationsUntilTapped);
    }

    [Fact]
    public void HideReferenceTranslations_WithNoLearner_IsNotSaved_AndReadsAsOff()
    {
        var log = new RecordingLogger();
        var prefs = Quiz(new WebPreferencesService(_path, _http, _circuit, log));

        SignIn(LearnerA);
        prefs.HideReferenceTranslationsUntilTapped = true;

        SignOut();
        prefs.HideReferenceTranslationsUntilTapped = true;
        Assert.False(prefs.HideReferenceTranslationsUntilTapped);
        Assert.Contains(log.Warnings, w => w.StartsWith("WebPreferencesService.Set(", StringComparison.Ordinal));
        Assert.Contains(log.Warnings, w => w.StartsWith("WebPreferencesService.Get(", StringComparison.Ordinal));

        SignIn(LearnerB);
        Assert.False(prefs.HideReferenceTranslationsUntilTapped);
    }

    [Fact]
    public void HideReferenceTranslations_OnTheCircuit_IsKeptPerLearner()
    {
        var prefs = Quiz(Adapter());

        _circuit.Current = new CircuitUserState("user-a", LearnerA);
        prefs.HideReferenceTranslationsUntilTapped = true;

        _circuit.Current = new CircuitUserState("user-b", LearnerB);
        Assert.False(prefs.HideReferenceTranslationsUntilTapped);

        _circuit.Current = new CircuitUserState("user-a", LearnerA);
        Assert.True(prefs.HideReferenceTranslationsUntilTapped);
    }

    private WebPreferencesService Adapter() =>
        new(_path, _http, _circuit, NullLogger<WebPreferencesService>.Instance);

    private static VocabularyQuizPreferences Quiz(WebPreferencesService adapter) =>
        new(NullLogger<VocabularyQuizPreferences>.Instance,
            new SpeechVoicePreferences(NullLogger<SpeechVoicePreferences>.Instance, adapter),
            adapter);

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
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private sealed class RecordingLogger : ILogger<WebPreferencesService>
    {
        public List<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
