using System.Text.Json.Nodes;
using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

/// <summary>"You again": which word comes up, and how the session asks for it.</summary>
public sealed class DailyReviewAgainTests
{
    private static readonly DateOnly Today = new(2030, 3, 10);
    private static readonly DateTime Now = new(2030, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static VocabularyWord Word(string id, string target, string meaning, VocabularyPartOfSpeech kind, LexicalUnitType type = LexicalUnitType.Word) =>
        new() { Id = id, TargetLanguageTerm = target, NativeLanguageTerm = meaning, PartOfSpeech = kind, LexicalUnitType = type, Language = "Korean" };

    private static readonly VocabularyWord Familiar = Word("familiar", "익숙하다", "to be familiar", VocabularyPartOfSpeech.Adjective);
    private static readonly VocabularyWord Weather = Word("weather", "날씨", "weather", VocabularyPartOfSpeech.Noun);

    private static readonly Dictionary<string, string> Texts = new()
    {
        ["book"] = "안녕하세요. 이 노래가 익숙해요. 날씨가 좋아요.",
        ["ghost"] = "누구세요? 익숙한 목소리인데? 몰라요.",
        ["ferry"] = "이제 익숙해졌어요. 오늘 날씨는 추워요.",
        ["copy"] = "이제 익숙해졌어요!",
        ["empty"] = "아무것도 없어요.",
    };

    private static DailyReviewLink Link(string word, string text, string? source = null) => new(word, text, "Title of " + text, source);

    private static Task<DailyReviewAgain?> ChooseAsync(DailyReviewLink[] links, string[]? leftOut = null, List<string>? read = null) =>
        DailyReviewAgainRules.ChooseAsync(new()
        {
            Language = "Korean", Day = Today, Words = [Familiar, Weather], Links = links, LeftOut = (leftOut ?? []).ToHashSet(),
        }, ids =>
        {
            read?.AddRange(ids);
            return Task.FromResult<IReadOnlyDictionary<string, string>>(Texts.Where(text => ids.Contains(text.Key)).ToDictionary());
        });

    [Fact]
    public async Task TheWordMetInTheMostPlacesComesUp_WithTheSentenceOfEach()
    {
        var again = await ChooseAsync([Link("familiar", "ferry", "drama"), Link("familiar", "ghost"), Link("familiar", "book", "class"),
            Link("weather", "ferry"), Link("weather", "book")]);

        again!.WordId.Should().Be("familiar");
        again.Count.Should().Be(3);
        again.Places.Select(place => place.Sentence).Should().Equal("이제 익숙해졌어요.", "익숙한 목소리인데?", "이 노래가 익숙해요.");
        again.Places.Select(place => place.Source).Should().Equal("drama", null, "class");
        again.Places[2].Title.Should().Be("Title of book");
    }

    [Fact]
    public async Task OnePlaceIsNotAgain()
    {
        var read = new List<string>();
        (await ChooseAsync([Link("familiar", "book"), Link("familiar", "book")], read: read)).Should().BeNull();
        read.Should().BeEmpty("no text has to be read to know that");
        (await ChooseAsync([Link("familiar", "book"), Link("familiar", "empty")])).Should().BeNull("a list can link a word its text does not hold");
        (await ChooseAsync([Link("familiar", "ferry"), Link("familiar", "copy")])).Should().BeNull("one text kept twice is one place");
    }

    [Fact]
    public async Task AWordLeftOutGivesItsPlaceToTheNext() =>
        (await ChooseAsync([Link("familiar", "ferry"), Link("familiar", "book"), Link("weather", "ferry"), Link("weather", "book")], ["familiar"]))!
            .WordId.Should().Be("weather");

    [Theory]
    [InlineData("Sentence", true, "2029-01-01", true)]
    [InlineData("Sentence", false, "2030-03-07", true)]
    [InlineData("Sentence", false, "2030-03-06", false)]
    [InlineData("Sentence", null, "2030-03-09", true)]
    [InlineData("Later", null, "2030-03-10", true)]
    [InlineData("Later", null, "2030-03-06", false)]
    [InlineData("Recall", true, "2030-03-10", false)]
    public void AWordUsedStaysAway_AndOnePutOffRests(string step, bool? right, string on, bool leftOut) =>
        DailyReviewAgainRules.LeavesOut(step, right, on, Today).Should().Be(leftOut);

    private static DailyReviewSession AtAgain(out DailyReviewAgain again)
    {
        again = new("familiar", "익숙하다", "to be familiar",
            [new("book", "Textbook", "class", "이 노래가 익숙해요."), new("ghost", "Ghost", null, "익숙한 목소리인데?")], 2);
        DailyReviewWordInfo cup = new("cup", "컵", "cup", "noun")
        {
            Row = new DailyReviewWord { Id = "row", UserProfileId = "me", VocabularyWordId = "cup", Language = "Korean", PickedOn = "2030-03-09", NextVisitOn = "2030-03-10" },
        };
        var session = DailyReviewSession.Create(new("me", "Korean", "English", Today, Today.AddDays(-1), [cup], [], [], []));
        session.Again = again;
        session.Begin();
        while (session.Current is { IsAgain: false } step)
        {
            _ = step.Kind == DailyReviewStepKind.Sentence ? session.Sentence("컵이 커요.", true, null, null, 1, Now) : session.Type("컵", 1, Now);
            session.Next(Now).Should().NotBeNull();
        }
        return session;
    }

    [Fact]
    public void ThePlacesComeFirst_ThenTheSentence_AndNoVisitIsMade()
    {
        var session = AtAgain(out _);
        session.ShowsPlaces.Should().BeTrue();
        session.Sentence("익숙해요.", true, null, null, 1, Now).Should().BeFalse("the places are still on screen");
        session.DontKnow(1, Now).Should().BeFalse();
        session.SetPlaceMeaning(session.Current!.Id, 1, " That voice is familiar. ").Should().BeTrue();
        session.Current!.Places[1].Meaning.Should().Be("That voice is familiar.");

        session.UseInSentence().Should().BeTrue();
        session.ShowsPlaces.Should().BeFalse();
        session.Sentence("저는 익숙해요.", false, "why", null, 900, Now).Should().BeTrue();
        session.ShowsPlaces.Should().BeFalse("an answered step does not go back to its places");
        var save = session.Next(Now)!;

        save.Word.Should().BeNull();
        save.Answer.Should().Match<DailyReviewAnswer>(answer => answer.Step == "Sentence" && answer.WasCorrect == false
            && answer.VocabularyWordId == "familiar" && answer.DailyReviewWordId == null);
        session.State.Finished.Should().BeTrue();
        session.State.Outcomes.Should().OnlyContain(outcome => outcome.WordId == "cup");
        session.Words.Should().OnlyContain(word => word.WordId == "cup");
    }

    [Fact]
    public void LaterEndsTheStep_AndKeepsThatTheWordWasPutOff()
    {
        var session = AtAgain(out _);
        var save = session.Later(Now)!;

        save.Answer.Should().Match<DailyReviewAnswer>(answer => answer.Step == "Later" && answer.WasCorrect == null && answer.UserInput == null);
        save.Word.Should().BeNull();
        save.State.Finished.Should().BeTrue();
        session.Later(Now).Should().BeNull();
        DailyReviewFacts.EarlierOf([("familiar", "2030-03-10", "Later", null, 0)]).Should().BeEmpty("putting a word off is not working on it");
    }

    [Fact]
    public void ASessionKeepsItsPlaces_AndOneSavedBeforeThereWereAnyIsStillRead()
    {
        var session = AtAgain(out var again);
        session.UseInSentence();
        var read = DailyReviewState.Read(session.State.ToJson(), "me", "2030-03-10")!;
        read.Steps[^1].Places.Should().Equal(again.Places);
        read.Answer.PlacesSeen.Should().BeTrue();

        var older = JsonNode.Parse(session.State.ToJson())!;
        foreach (var step in older["steps"]!.AsArray())
        {
            step!.AsObject().Remove("places").Should().BeTrue();
            step.AsObject().Remove("placeCount");
        }
        var before = DailyReviewState.Read(older.ToJsonString(), "me", "2030-03-10")!;
        before.Steps.Should().OnlyContain(step => !step.IsAgain);
        DailyReviewSession.Resume(new("me", "Korean", "English", Today, null, [], [], [], []), before).ShowsPlaces.Should().BeFalse();
    }
}
