using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// Issue 427: a pasted or uploaded vocabulary line whose term holds the delimiter inside double
// quotes (as a spreadsheet writes "to eat, to have") is one word with the whole term. The parser
// split on every delimiter, got three parts, and dropped the line without a word to the learner.
public sealed class VocabularyWordQuotedTermTests
{
    [Fact]
    public void QuotedMeaningHoldingAComma_IsOneWordWithTheWholeMeaning()
    {
        var words = VocabularyWord.ParseVocabularyWords("먹다,\"to eat, to have\"");

        var word = Assert.Single(words);
        Assert.Equal("먹다", word.TargetLanguageTerm);
        Assert.Equal("to eat, to have", word.NativeLanguageTerm);
    }

    /// <summary>The lines around a quoted one are still read, and each term is still trimmed.</summary>
    [Fact]
    public void QuotedLineAmongPlainLines_KeepsEveryLine()
    {
        var words = VocabularyWord.ParseVocabularyWords(
            "부엌, kitchen\r\n \"먹다, 드시다\" , \"to eat, to have\" \r\n물,water\r\n");

        Assert.Equal(3, words.Count);
        Assert.Equal("부엌", words[0].TargetLanguageTerm);
        Assert.Equal("kitchen", words[0].NativeLanguageTerm);
        Assert.Equal("먹다, 드시다", words[1].TargetLanguageTerm);
        Assert.Equal("to eat, to have", words[1].NativeLanguageTerm);
        Assert.Equal("물", words[2].TargetLanguageTerm);
        Assert.Equal("water", words[2].NativeLanguageTerm);
    }

    [Fact]
    public void QuotedTermHoldingATab_IsOneWordWhenTheDelimiterIsTab()
    {
        var words = VocabularyWord.ParseVocabularyWords("먹다\t\"to eat\tto have\"\r\n", "tab");

        var word = Assert.Single(words);
        Assert.Equal("먹다", word.TargetLanguageTerm);
        Assert.Equal("to eat\tto have", word.NativeLanguageTerm);
    }

    /// <summary>
    /// A spreadsheet writes a quote inside a quoted term doubled. The delimiter after it is still
    /// inside the term; the quotes themselves are removed, as the parser has always done.
    /// </summary>
    [Fact]
    public void DoubledQuoteInsideAQuotedTerm_DoesNotEndTheTerm()
    {
        var words = VocabularyWord.ParseVocabularyWords("\"말하다\",\"to say \"\"hi\"\", to speak\"");

        var word = Assert.Single(words);
        Assert.Equal("말하다", word.TargetLanguageTerm);
        Assert.Equal("to say hi, to speak", word.NativeLanguageTerm);
    }

    /// <summary>
    /// Only a quote that opens a term makes it a quoted one: an inch mark inside the term before
    /// does not swallow the delimiter after it.
    /// </summary>
    [Fact]
    public void QuoteInsideAnEarlierTerm_DoesNotOpenAQuotedTerm()
    {
        var word = Assert.Single(VocabularyWord.ParseVocabularyWords("5\" 못,\"nail, tack\""));

        Assert.Equal("5 못", word.TargetLanguageTerm);
        Assert.Equal("nail, tack", word.NativeLanguageTerm);
    }

    /// <summary>
    /// A quote that never closes: the term runs to the end of the line. With a tab as the
    /// delimiter, a tab before an opening quote is still the delimiter.
    /// </summary>
    [Theory]
    [InlineData("먹다,\"to eat, to have", "comma", "먹다", "to eat, to have")]
    [InlineData("먹다\t\t\"to eat\tto have\"", "tab", null, null)]
    public void UnclosedQuoteAndEmptyTermBeforeAQuotedOne(
        string line, string delimiter, string? target, string? meaning)
    {
        var words = VocabularyWord.ParseVocabularyWords(line, delimiter);

        if (target is null)
        {
            // Three terms (the middle one empty): left out, as a line of three always was.
            Assert.Empty(words);
            return;
        }

        var word = Assert.Single(words);
        Assert.Equal(target, word.TargetLanguageTerm);
        Assert.Equal(meaning, word.NativeLanguageTerm);
    }

    /// <summary>
    /// What was read before is read the same: a line with one delimiter is split there, whatever
    /// quotes it holds (an inch mark, a quote that never closes, a whole line in quotes).
    /// </summary>
    [Theory]
    [InlineData("\"먹다\",\"to eat\"", "먹다", "to eat")]
    [InlineData("못,5\" nail", "못", "5 nail")]
    [InlineData("5\" 못,nail", "5 못", "nail")]
    [InlineData("\"먹다,to eat\"", "먹다", "to eat")]
    [InlineData("\"먹다, to eat\" and more", "먹다", "to eat and more")]
    public void LineWithOneDelimiter_IsSplitThereAsBefore(string line, string target, string meaning)
    {
        var word = Assert.Single(VocabularyWord.ParseVocabularyWords(line));

        Assert.Equal(target, word.TargetLanguageTerm);
        Assert.Equal(meaning, word.NativeLanguageTerm);
    }

    /// <summary>
    /// A line that is not two terms is still left out: more than one delimiter outside quotes,
    /// or none at all.
    /// </summary>
    [Theory]
    [InlineData("먹다,to eat,to have")]
    [InlineData("먹다,\"to eat\",\"to have\"")]
    [InlineData("먹다")]
    [InlineData("")]
    public void LineThatIsNotTwoTerms_IsStillLeftOut(string line)
    {
        Assert.Empty(VocabularyWord.ParseVocabularyWords(line));
    }

    /// <summary>Issue 608: the parser says how many non-blank lines it left out; blank ones are not counted.</summary>
    [Fact]
    public void LinesThatAreNotTwoTerms_AreCounted_BlankLinesAreNot()
    {
        var words = VocabularyWord.ParseVocabularyWords(
            "먹다,to eat,to have\r\n\r\n   \n물,water\n먹다\n", "comma", out var unreadable);

        Assert.Single(words);
        Assert.Equal(2, unreadable);
    }
}
