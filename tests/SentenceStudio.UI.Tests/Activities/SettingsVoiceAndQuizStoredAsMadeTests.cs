using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.Speech;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Services.Theme;
using SentenceStudio.WebApp.Platform;
using SentenceStudio.WebUI.Services;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Settings, Voice &amp; Quiz (issue 614): a control's value is stored when it changes, on the page
/// the WebApp and the MAUI heads both run. Until then every control wrote only when Save Preferences
/// was pressed, so a learner who switched Autoplay Audio off and left still heard the quiz autoplay.
/// None of these tests presses Save Preferences.
/// </summary>
public sealed class SettingsVoiceAndQuizStoredAsMadeTests
{
    [Fact]
    public async Task Autoplay_SwitchedOff_IsStoredWithoutSavePreferences()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var stored = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        stored.AutoPlayVocabAudio.Should().BeTrue("a learner starts with autoplay on");

        await fixture.Renderer.ChangeElementAsync(id, "autoplay", false);

        stored.AutoPlayVocabAudio.Should().BeFalse("the quiz reads the stored value, not the page's field");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task EveryControl_IsStoredAsItChanges()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();

        await fixture.Renderer.ChangeElementAsync(id, "dirReverse", "NativeToTarget");
        await fixture.Renderer.ChangeElementAsync(id, "showMnemonic", false);
        await fixture.Renderer.ChangeElementAsync(id, "useAudioPrompt", false);
        await fixture.Renderer.ChangeElementAsync(id, "usePhotoPrompt", true);
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "6.5", "oninput");
        await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-two");

        quiz.DisplayDirection.Should().Be("NativeToTarget");
        quiz.ShowMnemonicImage.Should().BeFalse();
        quiz.UseAudioPrompt.Should().BeFalse();
        quiz.UsePhotoPrompt.Should().BeTrue();
        quiz.AutoAdvanceDuration.Should().Be(6500);
        voices.GetVoiceForLanguage("Korean").Should().Be("voice-two");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    // Issue 782: the word editor reads this switch as soon as it changes.
    [Fact]
    public async Task HideReferenceTranslations_SwitchedOn_IsStoredWithoutSavePreferences()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        fixture.Renderer.RenderedText(id).Should().Contain("Hide reference sentence translations until tapped");

        await fixture.Renderer.ChangeElementAsync(id, "hideReferenceTranslations", true);

        fixture.Preferences.Get("vocab_quiz_hide_reference_translations", false).Should().BeTrue();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task SwitchingTheLastModalityOff_KeepsTextOnAndSaysWhy()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "useAudioPrompt", false);
        fixture.Toasts.Clear();

        await fixture.Renderer.ChangeElementAsync(id, "useTextPrompt", false);

        quiz.UseTextPrompt.Should().BeTrue("a quiz with no prompt at all is not a quiz");
        quiz.UseAudioPrompt.Should().BeFalse();
        quiz.UsePhotoPrompt.Should().BeFalse();
        fixture.Toasts.Should().ContainSingle(t => t.Type == ToastType.Info);
    }

    [Fact]
    public async Task Autoplay_SwitchedOff_SurvivesANewAppInstanceOnTheSameStorage()
    {
        var storage = Path.Combine(Path.GetTempPath(), $"ss-614-{Guid.NewGuid():N}", "preferences.json");
        try
        {
            await using var fixture = await CreateAsync(NewWebPreferences(storage));
            var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

            await fixture.Renderer.ChangeElementAsync(id, "autoplay", false);
            await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-two");

            // A fresh app instance: the preferences file read again by new services, as after a restart.
            var restartedServices = new ServiceCollection();
            NewWebPreferences(storage)(restartedServices);
            await using var restarted = restartedServices.BuildServiceProvider();
            var quiz = restarted.GetRequiredService<VocabularyQuizPreferences>();
            quiz.AutoPlayVocabAudio.Should().BeFalse("the switch was stored in the file, not only in memory");
            restarted.GetRequiredService<SpeechVoicePreferences>().GetVoiceForLanguage("Korean").Should().Be("voice-two");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(storage)!, recursive: true);
        }
    }

    [Fact]
    public async Task SwitchingLanguage_ShowsAndKeepsEachLanguagesOwnVoice()
    {
        await using var fixture = await CreateAsync(services =>
            services.AddSingleton<IVoiceDiscoveryService>(new TwoVoices("korean-voice", "english-voice", "other-voice")));
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();
        voices.SetVoiceForLanguage("Korean", "korean-voice");
        voices.SetVoiceForLanguage("English", "english-voice");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        // Korean's voice must not follow the learner into English: Save would write it there.
        await fixture.Renderer.ChangeElementAsync(id, "language", "English");
        await fixture.Renderer.ClickElementAsync(id, "id", "savePreferences");
        voices.GetVoiceForLanguage("English").Should().Be("english-voice");
        voices.GetVoiceForLanguage("Korean").Should().Be("korean-voice");

        await fixture.Renderer.ChangeElementAsync(id, "voice", "other-voice");
        voices.GetVoiceForLanguage("English").Should().Be("other-voice");
        voices.GetVoiceForLanguage("Korean").Should().Be("korean-voice");

        await fixture.Renderer.ChangeElementAsync(id, "language", "Korean");
        await fixture.Renderer.ClickElementAsync(id, "id", "savePreferences");
        voices.GetVoiceForLanguage("Korean").Should().Be("korean-voice");
        voices.GetVoiceForLanguage("English").Should().Be("other-voice");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    // The WebApp's real preference store over a scratch file; wires the two preference classes on it.
    // The settings are stored per signed-in learner, so the test's flow signs one in on the circuit tier.
    private static Action<IServiceCollection> NewWebPreferences(string storagePath)
    {
        var circuit = new CircuitUserStateAccessor { Current = new CircuitUserState("identity-test", "learner-test") };
        return services =>
        {
            services.AddLogging();
            services.AddSingleton<IPreferencesService>(sp => new WebPreferencesService(
                storagePath,
                new HttpContextAccessor(),
                circuit,
                sp.GetRequiredService<ILogger<WebPreferencesService>>()));
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
        };
    }

    private static Task<ActivityPageFixture> CreateAsync(Action<IServiceCollection>? more = null) =>
        ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddSingleton<IVoiceDiscoveryService>(new TwoVoices());
            services.AddSingleton<IThemePreferenceStore, NothingStored>();
            services.AddSingleton<ThemeService>();
            services.AddSingleton<ReleaseNotesService>();
            services.AddSingleton<ITranscriptSentenceHarvestService>(
                ThrowingStub<ITranscriptSentenceHarvestService>.Create());
            services.AddSingleton<ICoachApiClient>(
                ThrowingStub<ICoachApiClient>.Create());
            services.AddSingleton<CoachWorkspaceState>();
            services.AddSingleton<CoachMemoryDirectory>();
            // The page loads its script module and reads the appearance cookie after rendering.
            services.AddSingleton<IJSRuntime>(new QuietBrowser());
            more?.Invoke(services);
        });

    private sealed class QuietBrowser : IJSRuntime, IJSObjectReference
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult(typeof(TValue) == typeof(IJSObjectReference) ? (TValue)(object)this : default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NothingStored : IThemePreferenceStore
    {
        public bool TryLoad(out AppearanceSelection selection)
        {
            selection = AppearanceSelection.Default;
            return false;
        }

        public ValueTask<AppearanceSelection?> LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<AppearanceSelection?>(null);

        public ValueTask SaveAsync(AppearanceSelection selection, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class TwoVoices(params string[] ids) : IVoiceDiscoveryService
    {
        private readonly string[] _ids = ids.Length > 0 ? ids : ["voice-one", "voice-two"];

        public Task<List<VoiceInfo>> GetVoicesForLanguageAsync(string language, bool forceRefresh = false) =>
            Task.FromResult(_ids.Select(id => new VoiceInfo { VoiceId = id, Name = id, Language = language }).ToList());

        public string? GetLanguageCode(string language) => null;
        public IReadOnlyList<string> SupportedLanguages => ["Korean"];
        public void ClearCache() { }
    }
}
