using System.Globalization;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services.Progress;
using Xunit;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>The Guided card says new words and words to review as they are, on every client.</summary>
public sealed class GuidedWordsTests
{
    [Theory]
    [InlineData("en", 12, 0, 12, "12 new words today")]
    [InlineData("en", 1, 0, 1, "1 new word today")]
    [InlineData("en", 0, 8, 8, "8 words in review today")]
    [InlineData("en", 0, 1, 1, "1 word in review today")]
    [InlineData("en", 4, 8, 12, "4 new words and 8 in review today")]
    [InlineData("en", 1, 1, 2, "1 new word and 1 in review today")]
    [InlineData("ko", 12, 0, 12, "오늘의 새 단어 12개")]
    [InlineData("ko", 0, 1, 1, "오늘 복습할 단어 1개")]
    [InlineData("ko", 1, 3, 4, "오늘의 새 단어 1개, 복습할 단어 3개")]
    // A plan read back from the store has no count on its step, and says the same as before the reload.
    [InlineData("en", 12, 0, null, "12 new words today")]
    // A plan without an insight.
    [InlineData("en", null, null, 5, "5 words in review today")]
    [InlineData("en", null, null, null, null)]
    [InlineData("en", 0, 0, 0, null)]
    public void TheLineNamesWhatIsNewAndWhatComesBack(string culture, int? fresh, int? review, int? due, string? line) =>
        StudyBoardRules.GuidedWords(key => AppResources.ResourceManager.GetString(key, new CultureInfo(culture))!, fresh, review, due).Should().Be(line);
}
