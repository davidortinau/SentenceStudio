using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.Speech;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Services.Theme;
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

    private static Task<ActivityPageFixture> CreateAsync() =>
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

    private sealed class TwoVoices : IVoiceDiscoveryService
    {
        public Task<List<VoiceInfo>> GetVoicesForLanguageAsync(string language, bool forceRefresh = false) =>
            Task.FromResult(new List<VoiceInfo>
            {
                new() { VoiceId = "voice-one", Name = "One", Language = language },
                new() { VoiceId = "voice-two", Name = "Two", Language = language },
            });

        public string? GetLanguageCode(string language) => null;
        public IReadOnlyList<string> SupportedLanguages => ["Korean"];
        public void ClearCache() { }
    }
}
