using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using static SentenceStudio.Native.Tests.Device.Starting.StartHost;

namespace SentenceStudio.Native.Tests.Device.Starting;

/// <summary>"Korean words by level": the list in the app, at the start and from the Library's Quick add.</summary>
public sealed class LevelWordsTests : IDisposable
{
    private readonly StartHost _host = new();

    public void Dispose() => _host.Dispose();

    private static string Text(string key) => LocalizationManager.Instance.GetString(key, new System.Globalization.CultureInfo("en"));

    private static LevelWordList Korean => LevelWords.For("Korean", "English")!;

    [Fact]
    public void The_list_has_two_levels_each_spelling_once_and_names_its_sources()
    {
        Assert.Equal((2, 881, 2809), (Korean.Levels, Korean.CountUpTo(1), Korean.CountUpTo(2)));
        Assert.Equal(Korean.Words.Count, Korean.Words.Select(word => word.Term).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Korean.Words, word => Assert.False(string.IsNullOrWhiteSpace(word.Term) || string.IsNullOrWhiteSpace(word.Meaning) || word.Meaning.Length > 110, word.Term));
        Assert.All(Korean.Words, word => Assert.All(word.Term, letter => Assert.True(letter is >= '가' and <= '힣', word.Term)));
        Assert.Contains("CC BY-SA 2.0 KR", Text(LevelWords.SourceTextKey));
        Assert.Contains("National Institute of Korean Language", Text(LevelWords.SourceTextKey));
        Assert.Null(LevelWords.For("German", "English"));
        Assert.Null(LevelWords.For("Korean", "German"));
    }

    [Theory]
    [InlineData("배", "belly, stomach")]
    [InlineData("배", "boat, ship")]
    [InlineData("배", "pear")]
    [InlineData("타다", "to ride, to get on")]
    [InlineData("가장", "most")]
    [InlineData("커피", "coffee")]
    [InlineData("쓰다", "to write")]
    public void A_word_has_the_meanings_a_learner_needs(string term, string meaning) =>
        Assert.Contains(meaning, Korean.Words.Single(word => word.Term == term).Meaning.Split("; "));

    [Fact]
    public async Task At_the_start_a_level_comes_with_the_tapped_words_and_none_twice()
    {
        var start = await _host.OpenSignedOutAsync();
        await start.StartAsync();
        Assert.Same(Korean, start.State.Levels);
        await start.ToggleAsync("친구");       // in level 1 too
        await start.ToggleAsync("감사합니다");  // in no level
        await start.ChooseLevelAsync(2);
        await start.ChooseLevelAsync(1);
        Assert.Equal((1, 882), (start.State.Level, start.State.WordCount));
        Assert.Equal("882 words", StartText.Count(start.State.WordCount, Text));
        await start.FinishWordsAsync();

        // Closed and opened again before the account.
        start = await _host.OpenSignedOutAsync();
        Assert.Equal((StartStep.Account, 1, 882), (start.State.Step, start.State.Level, start.State.WordCount));
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);

        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["Korean words, level 1|list|881", "Words from class|class|1", "Words from dramas|drama|1"], await ResourcesAsync());
        Assert.Equal(["882"], await _host.RowsAsync(A, "SELECT COUNT(*) FROM \"VocabularyWord\""));
        Assert.Equal(0, _host.AiCalls);
    }

    [Fact]
    public async Task Taken_back_or_with_another_language_no_level_is_left()
    {
        var start = await _host.OpenSignedOutAsync();
        await start.StartAsync();
        await start.ChooseLevelAsync(2);
        Assert.Equal(2809, start.State.WordCount);
        await start.ChooseLevelAsync(2);
        Assert.Equal((0, 0), (start.State.Level, start.State.WordCount));
        await start.ChooseLevelAsync(3);
        Assert.Equal(0, start.State.Level);
        await start.ChooseLevelAsync(1);
        await start.BackAsync();
        await start.ChooseLearningAsync("German");
        Assert.Equal((0, 0), (_host.Draft!.Level, start.State.WordCount));
    }

    [Fact]
    public async Task Quick_add_adds_what_is_missing_links_the_learners_own_words_and_is_quick()
    {
        await _host.RegisteredAsync(A, EmailA, at: DateTime.UtcNow.AddYears(-1));
        _host.Scope.Owner = A;
        await _host.WordAsync(A, "mine", "가게");
        var page = (await LevelAdding.OpenAsync(_host.Store, A, "Korean", "English"))!;
        Assert.Equal((1, 881, 2809), (page.Level, page.Count(1), page.Count(2)));
        Assert.Equal(881, await page.AddAsync(Text));
        await page.AddAsync(Text);
        Assert.Equal(["Korean words, level 1|list|881"], await ResourcesAsync());
        Assert.Equal(["mine|friend"], await _host.RowsAsync(A, "SELECT \"Id\", \"NativeLanguageTerm\" FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '가게'"));

        page = (await LevelAdding.OpenAsync(_host.Store, A, "Korean", "English"))!;
        Assert.Equal((true, 2, 1928), (page.IsAdded(1), page.Level, page.Count(2)));
        var clock = Stopwatch.StartNew();
        await page.AddAsync(Text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
        Assert.Equal(["2809"], await _host.RowsAsync(A, "SELECT COUNT(*) FROM \"VocabularyWord\""));
        page = (await LevelAdding.OpenAsync(_host.Store, A, "Korean", "English"))!;
        Assert.Equal((0, true), (page.Level, page.IsAdded(2)));

        // A level whose list was deleted can be added again: its words are linked, not made twice.
        await _host.ExecAsync(A, "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" IN (SELECT \"Id\" FROM \"LearningResource\" WHERE \"Title\" LIKE '%level 1')");
        await _host.ExecAsync(A, "DELETE FROM \"LearningResource\" WHERE \"Title\" LIKE '%level 1'");
        page = (await LevelAdding.OpenAsync(_host.Store, A, "Korean", "English"))!;
        Assert.Equal((1, 881), (page.Level, await page.AddAsync(Text)));
        Assert.Equal(["2809"], await _host.RowsAsync(A, "SELECT COUNT(*) FROM \"VocabularyWord\""));
        Assert.Null(await LevelAdding.OpenAsync(_host.Store, A, "German", "English"));
    }

    private Task<List<string>> ResourcesAsync() => _host.RowsAsync(A,
        """
        SELECT r."Title", r."SourceKind", COUNT(*) FROM "LearningResource" r
        JOIN "ResourceVocabularyMapping" m ON m."ResourceId" = r."Id" GROUP BY r."Id" ORDER BY r."Title"
        """);
}
