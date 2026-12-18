using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Vocabulary;

/// <summary>
/// The web word editor's Check Translation (issue 508): the shared prompt goes out, the shared
/// rule reads the reply, the result is in words, Use fills the field, and nothing is stored.
/// </summary>
public class WordEditTranslationCheckTests
{
    private static readonly Dictionary<string, string> Text = new()
    {
        ["VocabWordEdit_TranslationLooksRight"] = "\"{0}\" is a good translation of \"{1}\".",
        ["VocabWordEdit_TranslationSuggestion"] = "\"{0}\" may not be the right translation of \"{1}\". Suggested: \"{2}\".",
        ["VocabWordEdit_CheckTranslationFailed"] = "The translation could not be checked. Try again."
    };

    private static string T(string key) => Text[key];

    private static WordEditTranslationCheck Scripted(TranslationCheckDto? reply, List<string>? prompts = null) =>
        new(prompt =>
        {
            prompts?.Add(prompt);
            return Task.FromResult(reply);
        });

    [Fact]
    public async Task Suggestion_IsShownInWords_AndAsksWithTheSharedPrompt()
    {
        var prompts = new List<string>();
        var check = Scripted(new TranslationCheckDto
        {
            IsAccurate = false, SuggestedTranslation = "to eat", Explanation = "It means eat."
        }, prompts);

        await check.CheckAsync("먹다", "to drink", "Korean", "English");

        prompts.Should().ContainSingle().Which.Should().Be(
            VocabularyTranslationCheck.BuildPrompt("먹다", "to drink", "Korean", "English"));
        check.Outcome.Should().Be(WordEditTranslationCheckOutcome.Suggestion);
        check.Message(T).Should().Be("\"to drink\" may not be the right translation of \"먹다\". Suggested: \"to eat\".");
        check.Explanation.Should().Be("It means eat.");
    }

    [Fact]
    public async Task UseSuggestion_GivesTheTextForTheField_AndOnlyForTheCheckedEntry()
    {
        var check = Scripted(new TranslationCheckDto { IsAccurate = false, SuggestedTranslation = "to eat" });
        await check.CheckAsync("먹다", "to drink", null, (string?)null);

        // The target term was edited since: the suggestion is not put on the other word.
        check.TryUseSuggestion("마시다", "Korean").Should().BeNull();
        check.Outcome.Should().Be(WordEditTranslationCheckOutcome.Suggestion);

        check.TryUseSuggestion(" 먹다 ", "Korean").Should().Be("to eat");
        check.Outcome.Should().Be(WordEditTranslationCheckOutcome.None);
    }

    [Fact]
    public async Task AccurateTranslation_SaysSo_AndOffersNothingToUse()
    {
        var check = Scripted(new TranslationCheckDto { IsAccurate = true, SuggestedTranslation = "to eat" });
        await check.CheckAsync("먹다", "to eat", "Korean", "English");

        check.Message(T).Should().Be("\"to eat\" is a good translation of \"먹다\".");
        check.SuggestionAppliesTo("먹다", "Korean").Should().BeFalse();
    }

    [Fact]
    public async Task NoUsableReply_OrAFailure_SaysItCouldNotBeChecked()
    {
        var empty = Scripted(null);
        await empty.CheckAsync("먹다", "to eat", "Korean", "English");
        empty.Message(T).Should().Be(T("VocabWordEdit_CheckTranslationFailed"));
        empty.IsError.Should().BeTrue();

        Exception? seen = null;
        var failing = new WordEditTranslationCheck(_ => throw new InvalidOperationException("offline"));
        await failing.CheckAsync("먹다", "to eat", "Korean", "English", ex => { seen = ex; return Task.CompletedTask; });
        failing.IsError.Should().BeTrue();
        failing.Checking.Should().BeFalse();
        seen.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task MissingTerm_AsksNothing()
    {
        var prompts = new List<string>();
        var check = Scripted(new TranslationCheckDto { IsAccurate = true }, prompts);
        await check.CheckAsync("먹다", "  ", "Korean", "English");
        prompts.Should().BeEmpty();
        check.Outcome.Should().Be(WordEditTranslationCheckOutcome.None);
    }

    [Fact]
    public async Task WhileTheProfileAndTheAiArePending_TheCheckIsBusy_ThenShowsTheResult()
    {
        var profile = new TaskCompletionSource<string?>();
        var reply = new TaskCompletionSource<TranslationCheckDto?>();
        var prompts = new List<string>();
        var check = new WordEditTranslationCheck(prompt => { prompts.Add(prompt); return reply.Task; });

        var running = check.CheckAsync("먹다", "to drink", "Korean", () => profile.Task);

        // Blazor renders when the handler first yields: by then the button must read as busy.
        running.IsCompleted.Should().BeFalse();
        check.Checking.Should().BeTrue();
        prompts.Should().BeEmpty();

        profile.SetResult("English");
        await Task.Yield();
        check.Checking.Should().BeTrue();
        prompts.Should().ContainSingle();

        reply.SetResult(new TranslationCheckDto { IsAccurate = false, SuggestedTranslation = "to eat" });
        await running;
        check.Checking.Should().BeFalse();
        check.Message(T).Should().Be("\"to drink\" may not be the right translation of \"먹다\". Suggested: \"to eat\".");
    }

    [Fact]
    public async Task AFailingProfileLookup_IsAFailedCheck_AsksNothing_AndCanBeRetried()
    {
        var prompts = new List<string>();
        var check = Scripted(new TranslationCheckDto { IsAccurate = true }, prompts);
        Exception? seen = null;

        await check.CheckAsync("먹다", "to eat", "Korean",
            () => Task.FromException<string?>(new TimeoutException("database timeout")),
            ex => { seen = ex; return Task.CompletedTask; });

        seen.Should().BeOfType<TimeoutException>();
        prompts.Should().BeEmpty();
        check.Checking.Should().BeFalse();
        check.Message(T).Should().Be(T("VocabWordEdit_CheckTranslationFailed"));

        await check.CheckAsync("먹다", "to eat", "Korean", () => Task.FromResult<string?>("English"));
        prompts.Should().ContainSingle();
        check.Outcome.Should().Be(WordEditTranslationCheckOutcome.Accurate);
    }

    [Fact]
    public void ThePage_LooksUpTheProfileInsideTheCheck()
    {
        var page = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "SentenceStudio.UI", "Pages", "VocabularyWordEdit.razor"));
        var handler = page[page.IndexOf("private async Task CheckTranslation()", StringComparison.Ordinal)..];
        handler = handler[..handler.IndexOf("private void UseSuggestedTranslation", StringComparison.Ordinal)];
        // Nothing is awaited before the check starts, so the busy state renders at the first yield
        // and a failed lookup reaches the check's own failure handling.
        var beforeCheck = handler[..handler.IndexOf("await translationCheck.CheckAsync", StringComparison.Ordinal)];
        beforeCheck.Should().NotContain("await ");
        handler.Should().Contain("ProfileRepo.GetAsync()");
    }

    [Fact]
    public void ThePage_ShowsTheButtonForAnExistingWord_AndUsesTheSharedResourceKeys()
    {
        var page = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "SentenceStudio.UI", "Pages", "VocabularyWordEdit.razor"));
        page.Should().Contain("VocabWordEdit_CheckTranslation").And.Contain("VocabWordEdit_UseSuggestedTranslation");
        page.Should().Contain("WordEditTranslationCheck");
        // Using the suggestion only fills the field; storing stays with SaveWord.
        var use = page[page.IndexOf("private void UseSuggestedTranslation", StringComparison.Ordinal)..];
        use = use[..use.IndexOf('}', use.IndexOf("nativeLanguageTerm = suggestion", StringComparison.Ordinal))];
        use.Should().NotContain("Save").And.NotContain("Repo");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
