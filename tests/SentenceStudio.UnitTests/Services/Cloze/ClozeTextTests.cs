using System.Globalization;
using SentenceStudio.Shared.Services;
using Xunit;

namespace SentenceStudio.UnitTests.Services.Cloze;

public sealed class ClozeTextTests
{
    private static readonly ClozeText English = In("en"), Korean = In("ko");

    private static ClozeText In(string culture) => new(key =>
        SentenceStudio.Resources.Strings.AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))
            ?? throw new InvalidOperationException($"No text {key} in {culture}."));

    private static ClozeSentence Book => ClozeSentence.Of("친구한테 책을 빌렸어요.", "I borrowed a book from my friend.", "빌렸어요", "빌리다")!;

    [Fact]
    public void ASentenceHasItsBlank_AndCanBeFilled()
    {
        Assert.Equal(["친구한테 책을 ", "."], Book.Around.AsEnumerable());
        Assert.Equal("친구한테 책을 돌려줬어요.", Book.With(" 돌려줬어요 "));
        Assert.Equal(3, ClozeSentence.Of("물을 마시고 물을 줘요.", "", "물을", "물")!.Around.Length);
        Assert.Null(ClozeSentence.Of("책이 있어요.", "", "빌렸어요", "빌리다"));
        // The dictionary form stands in it when the used form does not.
        Assert.Equal("책", ClozeSentence.Of("책 있어요.", "", "책을", "책")!.Word);
    }

    [Fact]
    public void AWrongChoiceIsShownInTheSentence()
    {
        var said = English.Verdict(new(Book, false, "돌려줬어요", Typed: false));
        Assert.Equal(("The missing word is 빌렸어요", "You chose", "친구한테 책을 돌려줬어요."), (said.Title, said.Caption, said.Detail));
        Assert.Null(English.Difference(new(Book, false, "돌려줬어요", Typed: false)));
    }

    [Fact]
    public void AnotherParticleIsRight_AndTheSentencesOwnFormIsShown()
    {
        var sentence = ClozeSentence.Of("밥을 먹어요.", "I eat.", "밥을", "밥")!;
        Assert.True(ClozeRound.IsRight("밥", sentence.Word, typed: true));
        Assert.False(ClozeRound.IsRight("밥", sentence.Word, typed: false));
        var said = English.Verdict(new(sentence, true, "밥", Typed: true));
        Assert.Equal((true, "Correct", "In this sentence", "밥을"), (said.IsRight, said.Title, said.Caption, said.Detail));
        Assert.Null(English.Verdict(new(sentence, true, "밥을", Typed: true)).Detail);
    }

    [Fact]
    public void ATypedMissSaysWhatDiffers() =>
        Assert.Equal("One syllable is different: 렸, not 었.", English.Difference(new(Book, false, "빌었어요", Typed: true)));

    [Fact]
    public void TheRoundNamesTheWordsAsTheyAreLearned()
    {
        var password = ClozeSentence.Of("비밀번호를 잊어버렸어요.", "I forgot the password.", "잊어버렸어요", "잊어버리다")!;
        var said = English.Summary([new(Book, false, "빌었어요", true), new(password, false, "잃어버렸어요", false), new(Book, true, "빌렸어요", true)]);
        Assert.Equal(("Cloze finished", "1 of 3 right", "빌리다 and 잊어버리다 need another try."), (said.Label, said.Title, said.Body));
        Assert.Equal(["You wrote 빌었어요", "You chose 잃어버렸어요"], said.Missed.Select(line => line.Answered));
        Assert.Equal(["빌렸어요"], said.Right.AsEnumerable());
        Assert.Null(English.Summary([new(Book, true, "빌렸어요", true)]).Body);
        Assert.DoesNotContain("{", Korean.Summary([new(Book, false, "빌었어요", true)]).Body);
    }

    [Fact]
    public void AChoiceIsMarkedByTheRuleItIsGradedWith()
    {
        var article = ClozeSentence.Of("Der Hund schläft.", "The dog sleeps.", "Der", "der")!;
        ClozeAnswered chosen = new(article, ClozeRound.IsRight("der", article.Word, typed: false), "der", Typed: false);
        Assert.True(chosen.IsRight);
        Assert.Equal((true, false), ClozeRound.MarkOf("der", chosen));
        Assert.Equal((false, true), ClozeRound.MarkOf("Die", new(article, false, "Die", Typed: false)));
        Assert.Equal((false, false), ClozeRound.MarkOf("Der", null));
    }

    [Fact]
    public void EverySentenceHasAMark()
    {
        ClozeAnswered right = new(Book, true, "빌렸어요", true), wrong = right with { IsRight = false };
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Wrong, VocabQuizMark.Current, VocabQuizMark.Ahead], ClozeRound.Marks([right, wrong], 2, 4).AsEnumerable());
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Wrong, VocabQuizMark.Ahead, VocabQuizMark.Ahead], ClozeRound.Marks([right, wrong], 1, 4).AsEnumerable());
    }
}
