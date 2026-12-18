using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The Languages card on the Settings page the WebApp and the MAUI heads both run
/// (docs/settings-by-language.md, "Web and MAUI"): it sits between Appearance and Quiz, its
/// Language control is a select that both cards follow, and it holds the voice: the chosen study
/// language's, the native language's in All languages, both for a learner with one language.
/// </summary>
public sealed class SettingsLanguagesCardTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Fact]
    public async Task TheCards_AreAppearanceThenLanguagesThenQuiz()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        var titles = fixture.Renderer.ElementTexts(id, "h5", "class", value => value.Contains("ss-title3"));
        titles.Take(3).Should().Equal("Appearance", "Languages", "Quiz");
        titles.Should().NotContain("Voice & Quiz").And.NotContain("Learning Preferences");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheLanguageControl_IsASelect_ThatBothCardsFollow()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        Value(fixture, id, "language-settings-scope").Should().BeEmpty("the page opens on All languages");
        fixture.Renderer.ElementTexts(id, "option", "data-testid", value => value.StartsWith("language-settings-scope-", StringComparison.Ordinal))
            .Should().Equal("All languages", "Korean", "Spanish");
        fixture.Renderer.ElementTexts(id, "label", "for", value => value == "language-settings-scope").Should().Equal("Language");
        Hint(fixture, id, "language-settings-quiz-scope-hint").Should().Be("Applies to every language, unless a language has its own setting.");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Spanish");

        Value(fixture, id, "language-settings-scope").Should().Be("Spanish");
        Hint(fixture, id, "language-settings-scope-hint").Should().Be("Changes here apply to Spanish only.");
        Hint(fixture, id, "language-settings-quiz-scope-hint").Should().Be("Changes here apply to Spanish only.");
        await fixture.Renderer.ChangeElementAsync(id, "hideQuizChoices", true);
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-session-length", "45");
        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Spanish", LearnerSettings.QuizChoicesHidden, "true"),
            ("Spanish", LearnerSettings.SessionMinutes, "45"));

        // A language's row in the All languages list moves the select too.
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-language-korean");
        Value(fixture, id, "language-settings-scope").Should().Be("Korean");
        Hint(fixture, id, "language-settings-quiz-scope-hint").Should().Be("Changes here apply to Korean only.");

        // A language the learner does not study is not a choice.
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "German");
        Value(fixture, id, "language-settings-scope").Should().BeEmpty();
        Hint(fixture, id, "language-settings-quiz-scope-hint").Should().Be("Applies to every language, unless a language has its own setting.");
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheFirstVoice_ShownForAVoiceNoLongerOffered_IsStoredWhenChosen()
    {
        // The Korean default voice is not among these: the picker shows the first one, while
        // speech still uses the default.
        var offered = new OfferedVoices("voice-one", "voice-two");
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish",
            services => services.AddSingleton<IVoiceDiscoveryService>(offered));
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        Value(fixture, id, "language-settings-voice-korean").Should().Be("voice-one");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-one");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(("Korean", LearnerSettings.Voice, "voice-one"));
        voices.GetVoiceForLanguage("Korean").Should().Be("voice-one");
        fixture.Toasts.Should().BeEmpty();
    }

    [Fact]
    public async Task WithAStudyLanguageChosen_TheVoiceIsThatLanguages()
    {
        var offered = new OfferedVoices("voice-one", "voice-two", "voice-three");
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish",
            services => services.AddSingleton<IVoiceDiscoveryService>(offered));
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        VoicePickers(fixture, id).Should().Equal(("language-settings-voice-korean", "Voice"));
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Spanish");
        VoicePickers(fixture, id).Should().Equal(("language-settings-voice-spanish", "Voice"));
        offered.Asked.Should().EndWith("Spanish", "the list is read for the language shown");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-spanish", "voice-three");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.Voice, "voice-two"),
            ("Spanish", LearnerSettings.Voice, "voice-three"));
        voices.GetVoiceForLanguage("Korean").Should().Be("voice-two");
        voices.GetVoiceForLanguage("Spanish").Should().Be("voice-three");
        Value(fixture, id, "language-settings-voice-spanish").Should().Be("voice-three");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        Value(fixture, id, "language-settings-voice-korean").Should().Be("voice-two");
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty("the other learner holds nothing of this");
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task InAllLanguages_TheVoiceIsTheNativeLanguages_AndSaysSo()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        VoicePickers(fixture, id).Should().Equal(("language-settings-voice-english", "Voice for English"));

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-english", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(("English", LearnerSettings.Voice, "voice-two"));
        fixture.Services.GetRequiredService<SpeechVoicePreferences>().GetVoiceForLanguage("English").Should().Be("voice-two");
        Value(fixture, id, "language-settings-voice-english").Should().Be("voice-two");
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty();
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithOneStudyLanguage_BothVoicesAreShown_EachNamingItsLanguage()
    {
        await using var fixture = await CreateAsync("Korean", null);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        VoicePickers(fixture, id).Should().Equal(
            ("language-settings-voice-korean", "Voice for Korean"),
            ("language-settings-voice-english", "Voice for English"));

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-english", "voice-two");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("English", LearnerSettings.Voice, "voice-two"),
            ("Korean", LearnerSettings.Voice, "voice-two"));
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task ALanguageTheAppHasNoVoicesFor_HasNoVoiceControl()
    {
        var offered = new OfferedVoices();
        await using var fixture = await CreateAsync("Korean", "Korean,Japanese",
            services => services.AddSingleton<IVoiceDiscoveryService>(offered), native: "Chinese");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        VoicePickers(fixture, id).Should().BeEmpty("All languages shows the native language's voice, and Chinese has no list");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Japanese");
        VoicePickers(fixture, id).Should().BeEmpty("Japanese has no list");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        VoicePickers(fixture, id).Should().Equal(("language-settings-voice-korean", "Voice"));
        offered.Asked.Should().Equal("Korean");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheVoiceInUse_StoresNothing_AndARefusedOneIsSaidAndGoesBack()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");
        var stored = await SettingsPageFixture.RowsOfAsync(fixture, Owner);

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(stored, "the voice in use is not a change");
        fixture.Toasts.Should().BeEmpty();

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-voice-korean", "not a voice id");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(stored);
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        Value(fixture, id, "language-settings-voice-korean").Should().Be("voice-two");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheQuizCard_HoldsNoVoiceAndNoLanguageControl()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        fixture.Renderer.TryGetAttribute(id, "id", "voice", "value", out _).Should().BeFalse();
        fixture.Renderer.TryGetAttribute(id, "id", "language", "value", out _).Should().BeFalse();
        fixture.Renderer.ElementTexts(id, "label", "for", value => value.StartsWith("language-settings-voice-", StringComparison.Ordinal))
            .Should().ContainSingle("the page has one voice control");
    }

    private static async Task<ActivityPageFixture> CreateAsync(
        string target, string? targets, Action<IServiceCollection>? more = null, string? native = null)
    {
        var fixture = await SettingsPageFixture.CreateAsync(more);
        await SettingsPageFixture.StudyAsync(fixture, target, targets);
        if (native is not null)
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreach (var profile in await db.UserProfiles.ToListAsync())
                profile.NativeLanguage = native;
            await db.SaveChangesAsync();
        }
        return fixture;
    }

    // The voice pickers on the page, in order: the select's id and its label.
    private static List<(string Id, string Label)> VoicePickers(ActivityPageFixture fixture, int id)
    {
        var ids = new List<string>();
        foreach (var language in new[] { "korean", "english", "french", "german", "spanish", "japanese", "chinese" })
        {
            if (fixture.Renderer.TryGetAttribute(id, "id", $"language-settings-voice-{language}", "value", out _))
                ids.Add($"language-settings-voice-{language}");
        }
        var labels = fixture.Renderer.ElementTexts(id, "label", "for",
            value => value.StartsWith("language-settings-voice-", StringComparison.Ordinal));
        labels.Should().HaveCount(ids.Count, "each voice picker has one label");
        // The labels come in page order; the ids are matched to them by the label's text.
        return labels.Select(label => (ids.Single(picker => LabelFor(fixture, id, picker) == label), label)).ToList();
    }

    private static string LabelFor(ActivityPageFixture fixture, int id, string picker) =>
        fixture.Renderer.ElementTexts(id, "label", "for", value => value == picker).Single();

    private static string? Value(ActivityPageFixture fixture, int id, string elementId)
    {
        fixture.Renderer.TryGetAttribute(id, "id", elementId, "value", out var value).Should().BeTrue($"#{elementId} is shown");
        return value;
    }

    private static string Hint(ActivityPageFixture fixture, int id, string testId) =>
        fixture.Renderer.ElementTexts(id, "p", "data-testid", value => value == testId).Single();
}
