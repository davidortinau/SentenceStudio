using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using ProfilePage = SentenceStudio.WebUI.Pages.Profile;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The Voice &amp; Quiz card of Settings by language (docs/settings-by-language.md, "Quiz and
/// voice"), on the page the WebApp and the MAUI heads both run: it follows the page's language
/// picker, each change is the signed-in learner's row for the language shown, and the
/// preferences the quiz reads hold the values of the language being studied.
/// </summary>
public sealed class QuizVoiceSettingsTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;
    private const string All = LearnerSettings.AllLanguages;

    [Fact]
    public async Task LookingAtOneLanguageOfSeveral_AChangeIsThatLanguagesOwn_AndAResetTakesItAway()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();

        // The picker of the card at the top of the page is the one picker.
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-korean");
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ChangeElementAsync(id, "hideQuizChoices", true);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.QuizChoicesHidden, "true"),
            ("Korean", LearnerSettings.QuizDirection, "Mixed"));
        quiz.DisplayDirection.Should().Be("Mixed", "Korean is the language being studied");
        quiz.HideChoicesUntilRevealed.Should().BeTrue();
        Texts(fixture, id, "span", "language-settings-quiz-direction-own").Should().Equal("Only for Korean");
        Texts(fixture, id, "span", "language-settings-quiz-choices-hidden-own").Should().Equal("Only for Korean");
        Texts(fixture, id, "span", "language-settings-quiz-autoplay-own").Should().BeEmpty("autoplay follows All languages");
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty("the other learner holds nothing of this");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-quiz-direction-reset");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.QuizChoicesHidden, "true"),
            ("Korean", LearnerSettings.QuizDirection, null));
        quiz.DisplayDirection.Should().Be("TargetToNative", "Korean follows All languages again");
        quiz.HideChoicesUntilRevealed.Should().BeTrue("the other setting keeps its own value");
        Texts(fixture, id, "span", "language-settings-quiz-direction-own").Should().BeEmpty();
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty();
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task InAllLanguages_AChangeIsTheRowForAllLanguages_AndALanguagesOwnValueIsSaid()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();

        await fixture.Renderer.ChangeElementAsync(id, "autoplay", false);
        await fixture.Renderer.ChangeElementAsync(id, "dirReverse", "NativeToTarget");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            (All, LearnerSettings.QuizAutoplayWord, "false"),
            (All, LearnerSettings.QuizDirection, "NativeToTarget"));
        quiz.AutoPlayVocabAudio.Should().BeFalse();
        quiz.DisplayDirection.Should().Be("NativeToTarget");
        Texts(fixture, id, "p", "language-settings-quiz-direction-note").Should().BeEmpty("no language has its own yet");

        // Spanish takes its own direction: All languages says so, and Korean's quiz is unchanged.
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-spanish");
        Checked(fixture, id, "dirReverse").Should().BeTrue("Spanish shows the value for all languages until it has its own");
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-all");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            (All, LearnerSettings.QuizAutoplayWord, "false"),
            (All, LearnerSettings.QuizDirection, "NativeToTarget"),
            ("Spanish", LearnerSettings.QuizDirection, "Mixed"));
        Texts(fixture, id, "p", "language-settings-quiz-direction-note").Should().Equal("Spanish uses its own setting.");
        Checked(fixture, id, "dirReverse").Should().BeTrue("All languages shows its own value, not Spanish's");
        quiz.DisplayDirection.Should().Be("NativeToTarget", "the quiz reads the language being studied, Korean");
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty();
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithOneStudyLanguage_ThereIsNoPicker_AndAChangeIsTheRowForAllLanguages()
    {
        await using var fixture = await CreateAsync("Korean", null);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        fixture.Renderer.TryGetAttribute(id, "data-testid", "language-settings-scope-all", "class", out _)
            .Should().BeFalse("one language needs no picker");
        fixture.Renderer.TryGetAttribute(id, "data-testid", "language-settings-quiz-scope-hint", "class", out _)
            .Should().BeFalse("with no picker there is no language to name");

        await fixture.Renderer.ChangeElementAsync(id, "hideQuizChoices", true);

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.QuizChoicesHidden, "true"));
        Texts(fixture, id, "span", "language-settings-quiz-choices-hidden-own").Should().BeEmpty();
        fixture.Services.GetRequiredService<VocabularyQuizPreferences>().HideChoicesUntilRevealed.Should().BeTrue();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheValueAlreadyShown_StoresNothing()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-korean");

        // Korean shows Mixed because All languages holds it; asking for Mixed is not a change.
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "2");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.QuizDirection, "Mixed"));
        Texts(fixture, id, "span", "language-settings-quiz-direction-own").Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AVoiceBelongsToTheLanguageShown()
    {
        var offered = new OfferedVoices("voice-one", "voice-two", "voice-three");
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish",
            services => services.AddSingleton<IVoiceDiscoveryService>(offered));
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-korean");
        fixture.Renderer.TryGetAttribute(id, "id", "language", "value", out _)
            .Should().BeFalse("a language shows its own voice, with no language to pick");
        await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-two");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-spanish");
        offered.Asked.Should().EndWith("Spanish", "the list is read for the language shown");
        await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-three");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.Voice, "voice-two"),
            ("Spanish", LearnerSettings.Voice, "voice-three"));
        voices.GetVoiceForLanguage("Korean").Should().Be("voice-two");
        voices.GetVoiceForLanguage("Spanish").Should().Be("voice-three");

        // All languages asks which language, opening on the one being studied.
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-all");
        Attribute(fixture, id, "language", "value").Should().Be("Korean");
        Attribute(fixture, id, "voice", "value").Should().Be("voice-two");
        await fixture.Renderer.ChangeElementAsync(id, "language", "English");
        await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("English", LearnerSettings.Voice, "voice-two"),
            ("Korean", LearnerSettings.Voice, "voice-two"),
            ("Spanish", LearnerSettings.Voice, "voice-three"));
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty();
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task InAllLanguages_TheVoicePickerOpensOnTheLanguageBeingStudied()
    {
        await using var fixture = await CreateAsync("Spanish", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        Attribute(fixture, id, "language", "value").Should().Be("Spanish");

        await fixture.Renderer.ChangeElementAsync(id, "voice", "voice-two");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(("Spanish", LearnerSettings.Voice, "voice-two"));
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AValueTheSettingCannotHold_IsRefusedAndSaid_AndTheControlGoesBack()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-scope-korean");

        // The slider stops at 10 seconds; a longer time is not a value the setting holds.
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "17", "oninput");
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "17");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().BeEmpty();
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        Attribute(fixture, id, "autoAdvance", "value").Should().Be("2", "the slider is back on the stored value");
        quiz.AutoAdvanceDuration.Should().Be(2000);

        fixture.Toasts.Clear();
        await fixture.Renderer.ChangeElementAsync(id, "voice", "not a voice id");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().BeEmpty();
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        Attribute(fixture, id, "voice", "value").Should().NotBe("not a voice id");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AfterTheStudiedLanguageChangesOnTheProfilePage_TheQuizReadsThatLanguagesSettings()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish", services =>
        {
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<IAuthService>(ThrowingStub<IAuthService>.Create());
        });
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        var voices = fixture.Services.GetRequiredService<SpeechVoicePreferences>();
        var (settings, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        await fixture.Renderer.ClickElementAsync(settings, "data-testid", "language-settings-scope-spanish");
        await fixture.Renderer.ChangeElementAsync(settings, "dirReverse", "NativeToTarget");
        await fixture.Renderer.ChangeElementAsync(settings, "hideQuizChoices", true);
        quiz.DisplayDirection.Should().Be("TargetToNative", "Korean is being studied, and Spanish's values are its own");
        quiz.HideChoicesUntilRevealed.Should().BeFalse();

        var (_, profile) = await fixture.Renderer.RenderAsync<ProfilePage>();
        Members.Set(profile, "targetLanguage", "Spanish");
        await fixture.Renderer.InvokeAsync(profile, "SaveProfile");

        quiz.DisplayDirection.Should().Be("NativeToTarget", "the quiz now reads Spanish's settings");
        quiz.HideChoicesUntilRevealed.Should().BeTrue();

        Members.Set(profile, "targetLanguage", "Korean");
        await fixture.Renderer.InvokeAsync(profile, "SaveProfile");

        quiz.DisplayDirection.Should().Be("TargetToNative");
        quiz.HideChoicesUntilRevealed.Should().BeFalse();
        (await SettingsPageFixture.RowsOfAsync(fixture, Other)).Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    // Nothing but DeviceStudySettings writes the preferences the quiz and the speech code read:
    // a page that set one directly would be overwritten by the next apply, and would never
    // reach the learner's other devices.
    [Fact]
    public void NoSharedPageWritesAQuizOrVoicePreferenceItself()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md")))
            root = root.Parent;
        root.Should().NotBeNull("the repository root should be locatable from the test output directory");
        var setters = typeof(VocabularyQuizPreferences).GetProperties()
            .Where(property => property.SetMethod is { IsPublic: true }).Select(property => property.Name).ToArray();
        setters.Should().Contain(nameof(VocabularyQuizPreferences.DisplayDirection));
        var write = new System.Text.RegularExpressions.Regex(
            @"\.SetVoiceForLanguage\(|\.ResetLanguageToDefault\(|\.ResetToDefaults?\(|Preferences\.(Set|Remove)\(\s*""(vocab_quiz_|speech_voice_)"
            + @"|HideReferenceTranslationsKey|\.(" + string.Join("|", setters) + @")\s*=[^=]");

        var writers = Directory
            .EnumerateFiles(Path.Combine(root!.FullName, "src", "SentenceStudio.UI"), "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => File.ReadLines(path)
                .Where(line => write.IsMatch(line))
                .Select(line => $"{Path.GetFileName(path)}: {line.Trim()}"))
            .ToList();

        writers.Should().BeEmpty("a quiz or voice change goes through LearnerDeviceSettings");
    }

    private static async Task<ActivityPageFixture> CreateAsync(
        string target, string? targets, Action<IServiceCollection>? more = null)
    {
        var fixture = await SettingsPageFixture.CreateAsync(more);
        await SettingsPageFixture.StudyAsync(fixture, target, targets);
        return fixture;
    }

    // The text of the elements carrying a data-testid, empty when none is rendered.
    private static List<string> Texts(ActivityPageFixture fixture, int id, string element, string testId) =>
        fixture.Renderer.ElementTexts(id, element, "data-testid", value => value == testId);

    private static string? Attribute(ActivityPageFixture fixture, int id, string elementId, string attribute)
    {
        fixture.Renderer.TryGetAttribute(id, "id", elementId, attribute, out var value).Should().BeTrue($"#{elementId} is shown");
        return value;
    }

    private static bool Checked(ActivityPageFixture fixture, int id, string elementId) =>
        Attribute(fixture, id, elementId, "checked") == "True";
}
