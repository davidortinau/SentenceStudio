using FluentAssertions;
using SentenceStudio.Api.Coach.Agents;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Api.Tests.Coach.History;
using SentenceStudio.Api.Tests.Coach.Tools;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// Issue 755. Asked to take the learner to one of their words, Sam had nothing that opens a page:
/// the only rows under a reply were the plan list's, so Sam said it could not navigate and then,
/// a turn later, claimed it had opened the word. A word <c>get_vocabulary_word_detail</c> read now
/// reaches the reply as one row that opens the word's page. These go through the real
/// conversation and session services with a scripted coach.
/// </summary>
public class CoachRequestedWordRowTests
{
    private static CoachAgentTurnResult Reply(string text) => CoachDurableTurnTests.Reply(text);

    private static readonly PlanVocabularyEntry Kick = new("word-1", "차다", "to kick", 40, null);

    private static async Task<CoachTurnResponse> TurnAsync(
        CoachWriteTurnScope writeTurn, string learnerText, Action? whenTheModelRuns = null)
    {
        using var harness = new CoachConversationHarness(writeTurn: writeTurn);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("The row below opens 차다."));
        harness.Coach.OnRun = _ =>
        {
            whenTheModelRuns?.Invoke();
            return Task.CompletedTask;
        };

        var turn = await harness.TurnAsync(conversationId, learnerText);

        turn.IsOk.Should().BeTrue(turn.Detail);
        return turn.Value!.Result!;
    }

    [Fact]
    public async Task A_word_Sam_read_is_shown_under_the_reply_as_one_row_that_opens_its_page()
    {
        var writeTurn = new CoachWriteTurnScope();

        // What get_vocabulary_word_detail leaves on the turn when the model calls it.
        var response = await TurnAsync(writeTurn, "take me to the vocabulary entry for 차다",
            () => writeTurn.ReadWord = Kick);

        var list = response.WordList;
        list.Should().NotBeNull("the learner asked to open the word, and a row is how Sam opens it");
        list!.Kind.Should().Be(CoachWordListKind.RequestedWord);
        CoachWordListHeading.ResourceKey(list).Should().Be("Coach_WordList_Word");
        var row = list.Rows.Should().ContainSingle().Subject;
        row.WordId.Should().Be("word-1");
        row.TargetTerm.Should().Be("차다");
        row.NativeTerm.Should().Be("to kick");
        row.Destination.Should().BeEquivalentTo(CoachRouteCatalog.Build(
            CoachRouteName.Vocabulary,
            [new CoachRouteParameterDto(CoachRouteParameterKey.VocabularyWordId, "word-1")]));
    }

    [Fact]
    public async Task A_turn_that_read_no_word_shows_no_row()
    {
        var response = await TurnAsync(new CoachWriteTurnScope(), "take me to the vocabulary entry for 차다");

        response.WordList.Should().BeNull();
    }

    [Fact]
    public async Task A_plan_list_the_learner_asked_for_keeps_its_place()
    {
        var writeTurn = new CoachWriteTurnScope();

        var response = await TurnAsync(writeTurn, "show me the words in my plan", () =>
        {
            writeTurn.ListedWords = new SentenceStudio.Api.Coach.Tools.SamTools.CoachListedWords(
                WeakestFirst: false, [Kick, new PlanVocabularyEntry("word-2", "공", "ball", null, null)]);
            writeTurn.ReadWord = Kick;
        });

        response.WordList!.Kind.Should().Be(CoachWordListKind.PlanVocabulary);
        response.WordList.Rows.Select(row => row.WordId).Should().Equal("word-1", "word-2");
    }

    [Fact]
    public async Task The_word_detail_tool_hands_the_word_it_read_to_the_turn()
    {
        using var fixture = new CoachToolTestFixture();
        fixture.SeedProfile(CoachToolTestFixture.UserA);
        var word = fixture.SeedWord("사과", "apple");
        fixture.SeedProgress(CoachToolTestFixture.UserA, word.Id, masteryScore: 0.42f, totalAttempts: 10, correctAttempts: 7);
        fixture.Turn.ClientScreen = Screen("native.library");

        var detail = await fixture.VocabularyWordDetailTool.GetAsync(word.Id);

        fixture.Turn.ReadWord.Should().BeEquivalentTo(new PlanVocabularyEntry(word.Id, "사과", "apple", 42, null));
        detail.OpenRow.Should().Contain("shows one row");
    }

    private static CoachClientScreenContext Screen(
        string screenId, string? hiddenWordId = null, string platform = "ios", string? label = "사과") => new()
    {
        ScreenId = screenId,
        Platform = platform,
        AnswerHidden = hiddenWordId is not null,
        Items = hiddenWordId is null
            ? []
            : [new CoachClientScreenItem
            {
                Kind = CoachClientScreenItemKinds.VocabularyWord, Id = hiddenWordId, Label = label, Focus = true
            }]
    };

    [Theory]
    [InlineData("web", "quiz", true, "once they have answered")]
    public async Task A_screen_that_rules_the_row_out_leaves_no_row_and_tells_Sam_where_to_send_the_learner(
        string platform, string screenId, bool answerHidden, string say)
    {
        using var fixture = new CoachToolTestFixture();
        fixture.SeedProfile(CoachToolTestFixture.UserA);
        var word = fixture.SeedWord("사과", "apple");
        fixture.SeedProgress(CoachToolTestFixture.UserA, word.Id, masteryScore: 0.42f, totalAttempts: 10, correctAttempts: 7);
        fixture.Turn.ClientScreen = Screen(screenId, answerHidden ? word.Id : null, platform);
        fixture.Turn.ReadWord = Kick;

        var detail = await fixture.VocabularyWordDetailTool.GetAsync(word.Id);

        fixture.Turn.ReadWord.Should().BeNull("a word read earlier in the turn must not stay under this reply");
        detail.OpenRow.Should().Contain("No row is shown").And.Contain("Library").And.Contain(say);
        detail.TargetTerm.Should().Be("사과", "an explicit question about the word is still answered");
    }

    [Theory]
    [InlineData("ios", "native.vocabulary-quiz")]
    [InlineData("ios", "native.activity")]
    [InlineData("android", "native.vocabulary-quiz")]
    [InlineData("android", "native.activity")]
    public async Task On_iOS_and_Android_a_word_asked_for_during_a_quiz_or_activity_still_gets_its_row(
        string platform, string screenId)
    {
        // Review of pull request 764: the iOS Study tab keeps its quiz or activity while the
        // Library tab opens the word, and Android opens the word's page above the quiz or activity
        // (AndroidSliceShell.OnSamWordRequested), so the row has somewhere to go that loses nothing.
        using var fixture = new CoachToolTestFixture();
        fixture.SeedProfile(CoachToolTestFixture.UserA);
        var word = fixture.SeedWord("사과", "apple");
        fixture.SeedProgress(CoachToolTestFixture.UserA, word.Id, masteryScore: 0.42f, totalAttempts: 10, correctAttempts: 7);
        fixture.Turn.ClientScreen = Screen(screenId, platform: platform);

        var detail = await fixture.VocabularyWordDetailTool.GetAsync(word.Id);

        fixture.Turn.ReadWord.Should().NotBeNull();
        fixture.Turn.ReadWord!.WordId.Should().Be(word.Id);
        detail.OpenRow.Should().Contain("shows one row");
    }

    [Theory]
    [InlineData("ios", "사과")]
    [InlineData("ios", null)]
    [InlineData("android", "사과")]
    [InlineData("android", null)]
    public async Task On_iOS_and_Android_a_word_whose_answer_the_quiz_hides_gets_a_row_that_leaves_the_answer_out(
        string platform, string? shownOnScreen)
    {
        // Review of pull request 764: the learner asked to open the word their unanswered iOS quiz
        // is on. The Study tab keeps the quiz while the Library tab opens the word, so the row is
        // offered; it carries only what the screen already shows (nothing for an audio or photo
        // prompt) and no meaning, and the learner's tap is the confirmation.
        using var fixture = new CoachToolTestFixture();
        fixture.SeedProfile(CoachToolTestFixture.UserA);
        var word = fixture.SeedWord("사과", "apple");
        fixture.SeedProgress(CoachToolTestFixture.UserA, word.Id, masteryScore: 0.42f, totalAttempts: 10, correctAttempts: 7);
        fixture.Turn.ClientScreen = Screen("native.vocabulary-quiz", word.Id, platform, shownOnScreen);

        var detail = await fixture.VocabularyWordDetailTool.GetAsync(word.Id);

        detail.OpenRow.Should().Contain("shows one row").And.Contain("leaves the answer out")
            .And.Contain("Do not say the answer");
        var read = fixture.Turn.ReadWord;
        read.Should().BeEquivalentTo(new PlanVocabularyEntry(word.Id, shownOnScreen ?? "", "", 42, null));

        // Through the completed turn: the row under the reply opens the word and shows no answer.
        var writeTurn = new CoachWriteTurnScope();
        var response = await TurnAsync(writeTurn, "open the vocabulary entry for this word",
            () => writeTurn.ReadWord = read);
        var row = response.WordList!.Rows.Should().ContainSingle().Subject;
        row.NativeTerm.Should().BeEmpty("the quiz is still asking for it");
        row.TargetTerm.Should().Be(shownOnScreen ?? "");
        row.TargetTerm.Should().NotBe(shownOnScreen is null ? "사과" : "apple");
        row.Destination.Should().BeEquivalentTo(CoachRouteCatalog.Build(
            CoachRouteName.Vocabulary,
            [new CoachRouteParameterDto(CoachRouteParameterKey.VocabularyWordId, word.Id)]));
    }

    [Fact]
    public async Task A_reply_that_announces_the_row_is_not_an_empty_announcement()
    {
        // Review of pull request 764: "Here is the row that opens the word." announces what the
        // server attaches, so the model is not asked again and the row survives.
        var writeTurn = new CoachWriteTurnScope();
        using var harness = new CoachConversationHarness(writeTurn: writeTurn);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("Here is the row that opens the word."));
        harness.Coach.Script.Enqueue(Reply("A second reply that must not be used."));
        harness.Coach.OnRun = _ =>
        {
            writeTurn.ReadWord = Kick;
            return Task.CompletedTask;
        };

        var turn = await harness.TurnAsync(conversationId, "take me to the vocabulary entry for 차다");

        turn.IsOk.Should().BeTrue(turn.Detail);
        harness.Coach.RunCount.Should().Be(1);
        turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal("Here is the row that opens the word.");
        turn.Value.Result.WordList!.Rows.Should().ContainSingle().Which.WordId.Should().Be("word-1");
    }
}
