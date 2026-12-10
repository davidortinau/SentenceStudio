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

        await fixture.VocabularyWordDetailTool.GetAsync(word.Id);

        fixture.Turn.ReadWord.Should().BeEquivalentTo(new PlanVocabularyEntry(word.Id, "사과", "apple", 42, null));
    }
}
