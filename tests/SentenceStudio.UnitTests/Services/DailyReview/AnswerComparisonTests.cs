using System.Text;
using FluentAssertions;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class AnswerComparisonTests
{
    /// <summary>A row as text: a place that differs is in brackets, one that is not there is empty brackets.</summary>
    private static string Row(IEnumerable<AnswerCell> cells) => string.Concat(cells.Select(cell => cell.Differs ? $"[{cell.Text}]" : cell.Text));

    [Theory]
    [InlineData("고라요", "골라요", "[고]라요", "[골]라요")]
    [InlineData("고르어요", "골라요", "[고][르][어]요", "[골][라][]요")]
    [InlineData("골요", "골라요", "골[]요", "골[라]요")]
    [InlineData("고르으면", "고르면", "고르[으]면", "고르[]면")]
    [InlineData("먹다", "가요", "[먹][다]", "[가][요]")]
    [InlineData("골라요", "골라요", "골라요", "골라요")]
    [InlineData("Haus", "haus", "Haus", "haus")]
    public void LinesUpByTheFewestChanges(string wrote, string correct, string wroteRow, string correctRow)
    {
        var compared = AnswerComparison.Of(wrote, correct);

        (Row(compared.Wrote), Row(compared.Correct)).Should().Be((wroteRow, correctRow));
        compared.Wrote.Length.Should().Be(compared.Correct.Length, "the rows share their columns");
    }

    [Fact]
    public void SentencesLineUpWordByWord_AndAFullStopIsNoDifference()
    {
        var compared = AnswerComparison.OfSentences("지난 주에 여행 갈 거예요", "지난 주에 여행 갔어요.");
        (Row(compared.Wrote), Row(compared.Correct)).Should().Be(("지난주에여행[갈][거예요]", "지난주에여행[갔어요.][]"));
        AnswerComparison.OfSentences("메뉴가 골라요", "메뉴를 골라요.").Differences.Should().Be(1);
    }

    [Fact]
    public void NothingTyped_LeavesEveryPlaceEmpty()
    {
        var compared = AnswerComparison.Of("", "잊다");

        Row(compared.Wrote).Should().Be("[][]");
        compared.Differences.Should().Be(2);
    }

    [Fact]
    public void SyllablesTypedAsSeparateLettersAreTheSameSyllables() =>
        AnswerComparison.Of("골라요".Normalize(NormalizationForm.FormD), "골라요").Differences.Should().Be(0);

    [Theory]
    [InlineData("골라요", true)]
    [InlineData("아름다워요", true)]
    [InlineData("아름다웠었어요", false)]
    [InlineData("여행 가다", false)]
    [InlineData("ㄱ", false)]
    [InlineData("coffee", false)]
    [InlineData("", false)]
    public void SquaresAreForOneShortKoreanWord(string word, bool squares) =>
        AnswerComparison.InSquares(word).Should().Be(squares);
}
