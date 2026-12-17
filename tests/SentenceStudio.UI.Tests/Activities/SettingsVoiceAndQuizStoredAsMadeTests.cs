using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.UI.Tests.Settings;
using SentenceStudio.WebApp.Platform;
using SentenceStudio.WebUI.Services;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Settings, the quiz settings and the voices (issue 614): a control's value is stored when it changes, on the page
/// the WebApp and the MAUI heads both run, with no Save button. The value is the learner's row
/// (docs/settings-by-language.md), and the preferences the quiz and the speech code read follow
/// it at once. The learner here studies one language, so every quiz change is the row for all
/// languages.
/// </summary>
public sealed class SettingsVoiceAndQuizStoredAsMadeTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string All = LearnerSettings.AllLanguages;

    [Fact]
    public async Task Autoplay_SwitchedOff_IsStoredAsItChanges()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var stored = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        stored.AutoPlayVocabAudio.Should().BeTrue("a learner starts with autoplay on");
        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().BeEmpty("a learner who chose nothing has no rows");

        await fixture.Renderer.ChangeElementAsync(id, "autoplay", false);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.QuizAutoplayWord, "false"));
        stored.AutoPlayVocabAudio.Should().BeFalse("the quiz reads the preference, which follows the row");
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task EveryControl_IsStoredAsItChanges()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();

        await fixture.Renderer.ChangeElementAsync(id, "dirReverse", "NativeToTarget");
        await fixture.Renderer.ChangeElementAsync(id, "showMnemonic", false);
        await fixture.Renderer.ChangeElementAsync(id, "useAudioPrompt", false);
        await fixture.Renderer.ChangeElementAsync(id, "usePhotoPrompt", true);
        // The slider moving only moves its label; letting it go stores the value.
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "6.5", "oninput");
        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().NotContain(row => row.Name == LearnerSettings.QuizAdvanceMs);
        fixture.Renderer.RenderedText(id).Should().Contain("Auto-Advance Duration: 6.5 s");
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "6.5");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            (All, LearnerSettings.QuizAdvanceMs, "6500"),
            (All, LearnerSettings.QuizDirection, "NativeToTarget"),
            (All, LearnerSettings.QuizMnemonic, "false"),
            (All, LearnerSettings.QuizPromptAudio, "false"),
            (All, LearnerSettings.QuizPromptPhoto, "true"),
            ("Korean", LearnerSettings.Voice, "voice-two"));
        quiz.DisplayDirection.Should().Be("NativeToTarget");
        quiz.ShowMnemonicImage.Should().BeFalse();
        quiz.UseAudioPrompt.Should().BeFalse();
        quiz.UsePhotoPrompt.Should().BeTrue();
        quiz.AutoAdvanceDuration.Should().Be(6500);
        voices.GetVoiceForLanguage("Korean").Should().Be("voice-two");
        (await SettingsPageFixture.RowsOfAsync(fixture, ActivityPageFixture.OwnerB)).Should().BeEmpty();
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    // Issue 782: the word editor reads this switch as soon as it changes.
    [Fact]
    public async Task HideReferenceTranslations_SwitchedOn_IsStoredAsItChanges()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        fixture.Renderer.RenderedText(id).Should().Contain("Hide reference sentence translations until tapped");

        await fixture.Renderer.ChangeElementAsync(id, "hideReferenceTranslations", true);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.ReferenceTranslationsHidden, "true"));
        fixture.Preferences.Get("vocab_quiz_hide_reference_translations", false).Should().BeTrue();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task SwitchingTextOffLast_KeepsItOn_StoresNothing_AndSaysWhy()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "useAudioPrompt", false);
        fixture.Toasts.Clear();

        await fixture.Renderer.ChangeElementAsync(id, "useTextPrompt", false);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.QuizPromptAudio, "false"));
        quiz.UseTextPrompt.Should().BeTrue("a quiz with no prompt at all is not a quiz");
        quiz.UseAudioPrompt.Should().BeFalse();
        quiz.UsePhotoPrompt.Should().BeFalse();
        fixture.Toasts.Should().ContainSingle(t => t.Type == ToastType.Info);
        fixture.Renderer.TryGetAttribute(id, "id", "useTextPrompt", "checked", out var shown).Should().BeTrue();
        shown.Should().Be("True", "the switch goes back on");
    }

    [Fact]
    public async Task SwitchingTheLastOtherPromptOff_PutsTextBackOn_AndSaysWhy()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "useTextPrompt", false);
        quiz.UseTextPrompt.Should().BeFalse("audio is still on, so text may go off");
        fixture.Toasts.Should().BeEmpty();

        await fixture.Renderer.ChangeElementAsync(id, "useAudioPrompt", false);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            (All, LearnerSettings.QuizPromptAudio, "false"),
            (All, LearnerSettings.QuizPromptText, "true"));
        quiz.UseTextPrompt.Should().BeTrue();
        quiz.UseAudioPrompt.Should().BeFalse();
        fixture.Toasts.Should().ContainSingle(t => t.Type == ToastType.Info);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task Autoplay_SwitchedOff_SurvivesANewAppInstanceOnTheSameStorage()
    {
        var storage = Path.Combine(Path.GetTempPath(), $"ss-614-{Guid.NewGuid():N}", "preferences.json");
        try
        {
            await using var fixture = await SettingsPageFixture.CreateAsync(NewWebPreferences(storage));
            var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

            await fixture.Renderer.ChangeElementAsync(id, "autoplay", false);
            await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");

            (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
                (All, LearnerSettings.QuizAutoplayWord, "false"),
                ("Korean", LearnerSettings.Voice, "voice-two"));
            // A fresh app instance: the preferences file read again by new services, as after a restart.
            var restartedServices = new ServiceCollection();
            NewWebPreferences(storage)(restartedServices);
            await using var restarted = restartedServices.BuildServiceProvider();
            var quiz = restarted.GetRequiredService<VocabularyQuizPreferences>();
            quiz.AutoPlayVocabAudio.Should().BeFalse("the switch reached the file the quiz reads, not only memory");
            restarted.GetRequiredService<SpeechVoicePreferences>().GetVoiceForLanguage("Korean").Should().Be("voice-two");
            fixture.Toasts.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(storage)!, recursive: true);
        }
    }

    [Fact]
    public async Task EachLanguagesOwnVoice_IsShownAndKept()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync(services =>
            services.AddSingleton<IVoiceDiscoveryService>(new OfferedVoices("korean-voice", "english-voice", "other-voice")));
        // What the device held before voices were rows; opening the page moves it into rows.
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();
        fixture.Preferences.Set(SpeechVoicePreferences.GetPreferenceKey("Korean"), "korean-voice");
        fixture.Preferences.Set(SpeechVoicePreferences.GetPreferenceKey("English"), "english-voice");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var held = new[] { ("English", LearnerSettings.Voice, (string?)"english-voice"), ("Korean", LearnerSettings.Voice, "korean-voice") };
        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(held);
        // One study language: its voice and the native language's, each its own.
        ShownVoice(fixture, id, "korean").Should().Be("korean-voice");
        ShownVoice(fixture, id, "english").Should().Be("english-voice", "Korean's voice must not follow the learner into English");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-english", "other-voice");
        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("English", LearnerSettings.Voice, "other-voice"), ("Korean", LearnerSettings.Voice, "korean-voice"));
        voices.GetVoiceForLanguage("English").Should().Be("other-voice");
        voices.GetVoiceForLanguage("Korean").Should().Be("korean-voice");
        ShownVoice(fixture, id, "korean").Should().Be("korean-voice");
        ShownVoice(fixture, id, "english").Should().Be("other-voice");
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static string? ShownVoice(ActivityPageFixture fixture, int id, string language)
    {
        fixture.Renderer.TryGetAttribute(id, "id", $"language-settings-voice-{language}", "value", out var shown)
            .Should().BeTrue($"the {language} voice picker is shown");
        return shown;
    }

    // The WebApp's real preference store over a scratch file; wires the two preference classes on it.
    // The settings are stored per signed-in learner, so the test's flow signs one in on the circuit tier.
    private static Action<IServiceCollection> NewWebPreferences(string storagePath)
    {
        var circuit = new CircuitUserStateAccessor { Current = new CircuitUserState("identity-test", Owner) };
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
}
