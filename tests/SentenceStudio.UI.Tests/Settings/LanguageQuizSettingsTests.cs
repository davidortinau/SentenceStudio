using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using StudyPage = SentenceStudio.WebUI.Pages.Index;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The Quiz card of Settings by language (docs/settings-by-language.md, "Quiz and voice"), on
/// the page the WebApp and the MAUI heads both run: it follows the Languages card's Language
/// control, each change is the signed-in learner's row for the language shown, and the
/// preferences the quiz reads hold the values of the language being studied.
/// </summary>
public sealed class LanguageQuizSettingsTests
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

        // The Language control of the Languages card is the page's one.
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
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

    // Issue 789 on the web: the reveal delay is offered under Hide answer choices only while that
    // is on, as on iOS, and is the learner's row like the other quiz settings.
    [Fact]
    public async Task TheRevealDelay_ShowsOnlyWithHiddenChoices_AndIsTheLanguagesOwnRow()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");

        fixture.Renderer.TryGetAttribute(id, "id", "quizReveal5000", "value", out _)
            .Should().BeFalse("with the choices shown there is nothing to reveal");

        await fixture.Renderer.ChangeElementAsync(id, "hideQuizChoices", true);
        Checked(fixture, id, "quizReveal0").Should().BeTrue("tap only is the default");
        fixture.Renderer.ElementTexts(id, "label", "for", value => value.StartsWith("quizReveal", StringComparison.Ordinal))
            .Select(text => text.Trim()).Should().Equal("Tap only", "3 s", "5 s", "10 s");

        await fixture.Renderer.ChangeElementAsync(id, "quizReveal5000", "5000");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.QuizChoicesHidden, "true"),
            ("Korean", LearnerSettings.QuizChoicesRevealMs, "5000"));
        quiz.HideChoicesRevealDelayMs.Should().Be(5000, "Korean is the language being studied");
        Checked(fixture, id, "quizReveal5000").Should().BeTrue();
        Texts(fixture, id, "span", "language-settings-quiz-choices-reveal-own").Should().Equal("Only for Korean");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-quiz-choices-reveal-reset");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal(
            ("Korean", LearnerSettings.QuizChoicesHidden, "true"),
            ("Korean", LearnerSettings.QuizChoicesRevealMs, null));
        quiz.HideChoicesRevealDelayMs.Should().Be(0);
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
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Spanish");
        Checked(fixture, id, "dirReverse").Should().BeTrue("Spanish shows the value for all languages until it has its own");
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "");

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

        fixture.Renderer.TryGetAttribute(id, "id", "language-settings-scope", "value", out _)
            .Should().BeFalse("one language needs no Language control");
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
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");

        // Korean shows Mixed because All languages holds it; asking for Mixed is not a change.
        await fixture.Renderer.ChangeElementAsync(id, "dirMixed", "Mixed");
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "2");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().Equal((All, LearnerSettings.QuizDirection, "Mixed"));
        Texts(fixture, id, "span", "language-settings-quiz-direction-own").Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AValueTheSettingCannotHold_IsRefusedAndSaid_AndTheControlGoesBack()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");

        // The slider stops at 10 seconds; a longer time is not a value the setting holds.
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "17", "oninput");
        await fixture.Renderer.ChangeElementAsync(id, "autoAdvance", "17");

        (await SettingsPageFixture.RowsOfAsync(fixture, Owner)).Should().BeEmpty();
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        Attribute(fixture, id, "autoAdvance", "value").Should().Be("2", "the slider is back on the stored value");
        quiz.AutoAdvanceDuration.Should().Be(2000);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AfterTheStudiedLanguageChangesOnTheStudyPage_TheQuizReadsThatLanguagesSettings()
    {
        await using var fixture = await CreateAsync("Korean", "Korean,Spanish", services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton(System.Reflection.DispatchProxy.Create<
                SentenceStudio.Services.Progress.IProgressService,
                SentenceStudio.UI.Tests.Pages.DashboardStarterCreationTests.RecordingProgress>());
        });
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        var (settings, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        await fixture.Renderer.ChangeElementAsync(settings, "language-settings-scope", "Spanish");
        await fixture.Renderer.ChangeElementAsync(settings, "dirReverse", "NativeToTarget");
        await fixture.Renderer.ChangeElementAsync(settings, "hideQuizChoices", true);
        quiz.DisplayDirection.Should().Be("TargetToNative", "Korean is being studied, and Spanish's values are its own");
        quiz.HideChoicesUntilRevealed.Should().BeFalse();

        var (study, _) = await fixture.Renderer.RenderAsync<StudyPage>();
        await fixture.Renderer.ClickElementAsync(study, "data-testid", "study-language-option-spanish");

        quiz.DisplayDirection.Should().Be("NativeToTarget", "the quiz now reads Spanish's settings");
        quiz.HideChoicesUntilRevealed.Should().BeTrue();

        await fixture.Renderer.ClickElementAsync(study, "data-testid", "study-language-option-korean");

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
