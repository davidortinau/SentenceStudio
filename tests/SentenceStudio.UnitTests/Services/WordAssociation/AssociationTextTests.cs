using System.Globalization;
using SentenceStudio.Shared.Models;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.UnitTests.Services.WordAssociation;

public sealed class AssociationTextTests
{
    private static readonly AssociationText Text = new(key => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("en")) ?? throw new KeyNotFoundException(key));

    private static ClueGrade Answer(string text, bool related = true, bool sentence = false, string? corrected = null, string why = "Why.") =>
        new() { Text = text, Related = related, IsCloze = sentence, CorrectedText = corrected, Explanation = why };

    [Fact]
    public void ACorrectedAnswer_IsShownRight_WithWhatWasWritten()
    {
        var line = Text.Line(Answer("비행끼", corrected: "비행기", why: "Airplane"));
        Assert.Equal("비행기", line.Text);
        Assert.Equal("기", Assert.Single(line.Marked!.Value.SelectMany(word => word.Parts), part => part.Differs).Text);
        Assert.Equal("Airplane. You wrote 비행끼.", line.Why);
        Assert.Equal(1, line.Points);
    }

    [Theory]
    [InlineData("여권")]
    [InlineData("나는 여행을 정말 좋아하는 사람이에요")]
    public void ACorrectionThatIsNone_IsNotShownAsOne(string corrected)
    {
        var line = Text.Line(Answer("여권", corrected: corrected));
        Assert.Equal(("여권", "Why."), (line.Text, line.Why));
        Assert.Null(line.Marked);
    }

    [Fact]
    public void Points_AndCounts()
    {
        ClueGrade[] answers = [Answer("비행기"), Answer("친구랑 제주도에 갔어요", sentence: true), Answer("지우개", related: false, sentence: true)];
        Assert.Equal([1, 2, 0], answers.Select(AssociationText.Points));
        Assert.Equal("2 of 3 go with it", Text.Checked(answers));
        Assert.Equal("1 of 2 goes with it", Text.Checked([answers[0], answers[2]]));
        Assert.Equal(("1 point", "2 points", "No link"), (Text.PointCount(1), Text.PointCount(2), Text.PointCount(0)));
        Assert.Equal(("Check 1 answer", "Check 4 answers"), (Text.Check(1), Text.Check(4)));
    }

    [Fact]
    public void ASentenceWithAFullStop_DoesNotGetASecondMark()
    {
        var answer = Answer("카패에 갔어요.", sentence: true, corrected: "카페에 갔어요.", why: "A trip");
        var line = Text.Line(answer);
        Assert.Equal(("카페에 갔어요.", "A trip. You wrote 카패에 갔어요."), (line.Text, line.Why));
        Assert.Equal("카페에 갔어요. 2 points. A trip. You wrote 카패에 갔어요.", line.Said);
        Assert.Equal("카페에 갔어요, 친구", Text.Finish([new("동네", null, [answer, Answer("친구")])], AssociationBest.None).Words.Single().Answers);
    }

    [Fact]
    public void TheFinish_ListsTheAnswersOfEachWord()
    {
        AssociationWord[] words = [new("여행", "travel", [Answer("비행끼", corrected: "비행기"), Answer("지우개", related: false)]), new("약속", "appointment", [Answer("친구를 만나요", sentence: true)]), new("밤", "night", [Answer("돌", related: false)])];
        var finish = Text.Finish(words, AssociationBest.Ever);
        Assert.Equal("3 points, your best round yet", finish.Title);
        Assert.Equal("2 of your 4 answers went with the word. 1 was a full sentence.", finish.Body);
        Assert.Equal([new("여행", "1 point", "비행기"), new("약속", "2 points", "친구를 만나요"), new("밤", "No link", "돌")], finish.Words.AsEnumerable());
        Assert.Equal("3 points, your best this week", Text.Finish(words, AssociationBest.Week).Title);
        Assert.Equal("3 points", Text.Finish(words, AssociationBest.None).Title);
        var skipped = Text.Finish([], AssociationBest.None);
        Assert.Equal(("You skipped every word", null, null), (skipped.Title, skipped.Body, skipped.ListTitle));
    }
}
