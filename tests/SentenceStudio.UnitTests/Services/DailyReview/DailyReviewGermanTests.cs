using System.Globalization;
using System.Resources;
using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class DailyReviewGermanTests
{
    private static readonly DateTime Now = new(2030, 3, 12, 15, 0, 0, DateTimeKind.Utc);
    private static readonly ResourceManager Resources = new("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
    private readonly DailyReviewText _text = new(key => Resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);

    private static DailyReviewSession AtRecall()
    {
        DailyReviewWordInfo dog = new("dog", "der Hund", "dog", "noun", Misses: 2);
        var session = DailyReviewSession.Create(new("me", "German", "English", new(2030, 3, 12), null, [], [dog],
            [dog, new("cat", "die Katze", "cat", "noun"), new("house", "das Haus", "house", "noun")], []));
        session.Begin();
        while (session.Current!.Kind != DailyReviewStepKind.Recall)
        {
            session.Choose(session.Current.Options.ToList().FindIndex(option => option.IsRight), 1000, Now);
            session.Next(Now);
        }
        return session;
    }

    [Fact]
    public void TheWrongArticleIsAMiss_AndIsTypedAgainWithTheRightOne()
    {
        var session = AtRecall();
        session.Type("die Hund", 1000, Now).Should().BeTrue();
        session.Answer.Verdict.Should().Be(DailyReviewVerdict.Wrong);
        session.Type("Hund", 1000, Now).Should().BeFalse("the article is what was missed");
        session.Type("der Hund", 1000, Now).Should().BeTrue();
        session.Answer.MustRetype.Should().BeFalse();
    }

    [Theory]
    [InlineData("Hund", "Correct! Full form: der Hund")]
    [InlineData("der Hund", "Correct")]
    public void AMissingArticleIsRight_AndSaid(string typed, string title)
    {
        var session = AtRecall();
        session.Type(typed, 1000, Now);
        session.Answer.Verdict.Should().Be(DailyReviewVerdict.Right);
        _text.Feedback(session.Current!, session.Answer)!.Title.Should().Be(title);
    }

    [Theory]
    [InlineData("You wrote \"die Hund\" first, then got \"der Hund\" on your own. You're closer than you think.", false, true)]
    [InlineData("You wrote \"die Hundin\" first, then got \"der Hund\" on your own.", false, false)]
    [InlineData("You wrote Hunnd first and then got it right on your own.", false, false)]
    [InlineData("You wrote 'Hunnd' first and then got it right on your own.", false, false)]
    [InlineData("That was a fine try at schönes today, and tomorrow starts from there.", false, false)]
    [InlineData("Tomorrow starts from a good place. The article came out right on Tuesday, in German.", false, true)]
    [InlineData("처음에는 die Hund라고 썼지만 나중에 der Hund를 바로 썼어요. 내일도 이렇게 해 봐요.", true, true)]
    [InlineData("처음에는 Hundin이라고 썼지만 나중에 바로 썼어요. 내일도 이렇게 해 봐요.", true, false)]
    public void ANoteNamesOnlyGermanThatIsInTheFacts(string note, bool korean, bool used) =>
        (DailyReviewNotes.Read(note, new("", null, null, [], 0, null, null, "wrong, answered \"die Hund\", the right answer is \"der Hund\"", true), korean, "German") is not null)
            .Should().Be(used);

    [Fact]
    public void TheNoteIsAskedForWithoutKorean_AndTheKoreanOneIsUnchanged()
    {
        DailyReviewNotes.Prompt("facts", "German", "English").Should().NotContain("드러요").And.Contain("Put every German word in double quotation marks.\nNever explain");
        DailyReviewNotes.Prompt("facts", "Korean", "English").Should().NotContain("quotation marks").And.Contain("You wrote 드러요 first, then got 들어요 on your own a few minutes later.\nCatching");
    }

    [Theory]
    [InlineData("Korean", true, "Conjugation_EmptyTitle")]
    [InlineData("", true, "Conjugation_EmptyTitle")]
    [InlineData("German", true, "Conjugation_NoRulesTitle")]
    [InlineData("German", false, "DailyReview_EmptyTitle")]
    public void ConjugationIsLeftOutWithoutFormRules_AndItsPageSaysWhy(string language, bool conjugation, string key)
    {
        _text.Empty(conjugation, language).Title.Should().Be(_text[key]).And.NotBeEmpty();
        StudyBoardRules.Visible(StudyActivityFilter.Build, StudyFocus.SelfStudy, [], language).Any(tile => tile.Route == StudyBoardRules.ConjugationRoute)
            .Should().Be(language != "German");
    }
}
