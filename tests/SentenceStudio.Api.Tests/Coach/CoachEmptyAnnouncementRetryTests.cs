using FluentAssertions;
using SentenceStudio.Api.Coach.Agents;
using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Api.Coach.Opportunities;
using SentenceStudio.Api.Coach.Runtime;
using SentenceStudio.Api.Tests.Coach.History;
using SentenceStudio.Api.Tests.Coach.Opportunities;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Coach.Intent;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// Issue 289. A plain reply was shown exactly as the model wrote it, so a reply that said example
/// sentences were being given and then ended reached the learner with nothing in it (issues 268
/// and 281). The reply on issue 268 ended with a full stop, not a colon. These go through the
/// real conversation and session services with a scripted coach, and every test builds against
/// the code before the fix.
/// </summary>
public class CoachEmptyAnnouncementRetryTests
{
    private const string Answer = "1. 공을 차요. 2. 문을 발로 찼어요. 3. 축구공을 세게 찼어요.";

    private static CoachAgentTurnResult Reply(string text, long inputTokens = 0, long outputTokens = 0) =>
        CoachDurableTurnTests.Reply(text) with { Usage = new CoachRunUsage(inputTokens, outputTokens, 0m) };

    private const string English = "en-US";
    private const string Korean = "ko-KR";
    private const string Spanish = "es-ES";
    private const string Japanese = "ja-JP";
    private const string French = "fr-FR";
    private const string German = "de-DE";
    private const string Chinese = "zh-CN";
    private const string Italian = "it-IT";

    // The harness's own learner: the display language is English and Korean is studied.
    private static Task<(CoachConversationHarness Harness, IReadOnlyList<string> Shown)> TurnAsync(
        params CoachAgentTurnResult[] script) => TurnAsync(English, script);

    /// <summary>
    /// A turn for a learner with this display language. One who reads Korean studies English, and
    /// any other learner studies Korean.
    /// </summary>
    private static Task<(CoachConversationHarness Harness, IReadOnlyList<string> Shown)> TurnAsync(
        string displayLanguageTag, params CoachAgentTurnResult[] script) =>
        TurnForAsync(displayLanguageTag, displayLanguageTag == Korean ? English : Korean, script);

    /// <summary>
    /// A turn for a learner with this display language who studies this language (issue 360).
    /// With no display language set the first language is the display language, so both are it.
    /// </summary>
    private static async Task<(CoachConversationHarness Harness, IReadOnlyList<string> Shown)> TurnForAsync(
        string displayLanguageTag, string studiedLanguageTag, params CoachAgentTurnResult[] script)
    {
        var harness = new CoachConversationHarness();
        harness.App.Languages.Profile = new SentenceStudio.Api.Coach.Application.CoachLanguageProfile(
            TargetLanguageTag: studiedLanguageTag,
            DisplayLanguageTag: displayLanguageTag,
            NativeLanguageTag: displayLanguageTag);
        var conversationId = await harness.CreateConversationAsync();
        foreach (var result in script)
        {
            harness.Coach.Script.Enqueue(result);
        }

        var turn = await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");

        turn.IsOk.Should().BeTrue(turn.Detail);
        return (harness, turn.Value!.Result!.Messages.Select(message => message.Text).ToList());
    }

    [Theory]
    [InlineData("Here are three Korean-only example sentences:")]
    [InlineData("차다를 쓴 예문 세 개입니다：")]
    // The reply on issue 268, in the session's own words: it ends with a full stop.
    [InlineData("You mean the word on screen. I will not give the answer away; here are three Korean-only "
        + "example sentences that use it without giving away the quiz choice.")]
    [InlineData("Sure! Here's a set of example sentences for you.")]
    [InlineData("다음은 예문 세 개입니다.", Korean)]
    // Issue 326: quotation marks near an announcement do not hide it. The phrase is outside them,
    // an apostrophe is not a quotation mark, and a quoted phrase does not cover an unquoted one.
    [InlineData("\"차다\" means to kick. Here are three example sentences that use it.")]
    [InlineData("For \"차다\", here are three example sentences.")]
    [InlineData("Don't worry, here's a set of example sentences for you.")]
    [InlineData("That is the learners' favourite, so here are three example sentences.")]
    [InlineData("Here are three example sentences that use \"here are\".")]
    [InlineData("\"차다\"는 이렇게 써요.\nHere are three example sentences.")]
    [InlineData("'차다'를 쓴 예문은 다음과 같습니다.", Korean)]
    [InlineData("‘차다’를 쓴 예문은 다음과 같습니다.", Korean)]
    // Issue 331: emphasis near an announcement does not hide it. An announcement that is itself
    // in emphasis, from the start of the message, of a line or of a sentence, is still one; so
    // is one after a word in emphasis, and a mark that is not emphasis opens nothing.
    [InlineData("**Here are three example sentences.**")]
    [InlineData("*Here are three example sentences.*")]
    [InlineData("__Here are three example sentences.__")]
    [InlineData("`Here are three example sentences.`")]
    [InlineData("Sure! **Here are three example sentences.**")]
    [InlineData("**Sure!** *Here are three example sentences.*")]
    [InlineData("차다는 이렇게 써요.\n**Here are three example sentences.**")]
    [InlineData("For **차다**, here are three example sentences.")]
    [InlineData("**차다**를 쓴 예문은 다음과 같습니다.", Korean)]
    [InlineData("The word is kick_ball in the list, and here are three example sentences.")]
    [InlineData("That is 2*3 words, and here are three example sentences.")]
    [InlineData("* Here are three example sentences.")]
    [InlineData("The plural is **kick**s, and here are three example sentences.")]
    [InlineData("See the note below*. Here are three example sentences.")]
    [InlineData("Sure, **here are three example sentences.**")]
    [InlineData("Good question, and *here's a set of example sentences for you.*")]
    [InlineData("In English you say *Hello.* **Here are three example sentences.**")]
    // The review of pull request 348: emphasis after a comma, a semicolon or a dash is the
    // reply's own clause, in a capital or in Korean as much as in small letters.
    [InlineData("Sure, **Here are three example sentences.**")]
    [InlineData("좋아요, **다음은 예문 세 개입니다.**", Korean)]
    [InlineData("Sure, *Here are three example sentences.*")]
    [InlineData("네， __아래는 예문 세 개입니다.__", Korean)]
    [InlineData("Good question; **Here's a set of example sentences for you.**")]
    [InlineData("Sure - **Here are three example sentences.**")]
    [InlineData("좋아요 – **다음은 예문 세 개입니다.**", Korean)]
    [InlineData("**Sure**, **Here are three example sentences.**")]
    [InlineData("**Sure,** *Here are three example sentences.*")]
    [InlineData("For **차다**, **Here are three example sentences.**")]
    [InlineData("In English you say *Hello.* Sure, **The following are three example sentences.**")]
    // Issue 330: an announcement is written in the display language, so the Korean rows above are
    // for a learner who reads Korean. A colon ends an announcement in any language, an English
    // announcement is read for a tag without a region, and a display language that is neither
    // English nor Korean keeps both lists.
    [InlineData("아래는 예문 세 개입니다.", Korean)]
    [InlineData("차다를 쓴 예문 세 개입니다：", Korean)]
    [InlineData("Here are three example sentences that use it.", "en")]
    [InlineData("Here are three example sentences that use it.", Japanese)]
    // Issue 360: such a display language keeps both lists only when the language studied is
    // neither English nor Korean too. When it is one of them, the other's list is kept, for a
    // reply that fell back to it, and a colon still ends an announcement in any language.
    [InlineData("다음은 예문 세 개입니다.", Japanese, Spanish)]
    [InlineData("Here are three example sentences that use it.", Japanese, Spanish)]
    [InlineData("Here are three example sentences that use it.", Spanish, Korean)]
    [InlineData("다음은 예문 세 개입니다.", Spanish, English)]
    [InlineData("Aquí tienes tres frases de ejemplo:", Spanish, Korean)]
    [InlineData("Aquí tienes tres frases de ejemplo:", Spanish, English)]
    // Issue 460: the five other first languages the app offers have phrases of their own. A
    // learner who set no display language is written to in their first one, and each of these
    // ends with a full stop: before, it was shown as it is. Japanese and Chinese put no space
    // between words, so a phrase there follows the word before it directly.
    [InlineData("Aquí tienes tres frases de ejemplo.", Spanish)]
    [InlineData("¡Claro! Aquí están las tres frases que pediste.", Spanish)]
    [InlineData("Te pongo tres frases de ejemplo a continuación.", Spanish)]
    [InlineData("Aquí tienes tres frases de ejemplo.", Spanish, English)]
    [InlineData("Voici trois phrases d'exemple.", French)]
    [InlineData("Vous trouverez trois phrases d'exemple ci-dessous.", French)]
    [InlineData("Hier sind drei Beispielsätze.", German)]
    [InlineData("Die drei Beispielsätze lauten wie folgt.", German)]
    [InlineData("以下は例文です。", Japanese)]
    [InlineData("例文は以下の通りです。", Japanese)]
    [InlineData("もちろんです！こちらが例文です。", Japanese)]
    [InlineData("以下是三个例句。", Chinese)]
    [InlineData("三个例句如下。", Chinese)]
    [InlineData("好的！下面是三个例句。", Chinese)]
    [InlineData("**Aquí tienes tres frases de ejemplo.**", Spanish)]
    // 以下 where it bounds nothing is still "the following": after a clause mark, a colon or a
    // Japanese particle, and inside emphasis.
    [InlineData("例文を以下に示します。", Japanese)]
    [InlineData("**以下は例文です。**", Japanese)]
    [InlineData("好的，以下是三个例句。", Chinese)]
    [InlineData("注意：以下是三个例句。", Chinese)]
    // A display language that still has no phrases of its own reads what it read before.
    [InlineData("Here are three example sentences that use it.", Italian)]
    public async Task An_announcement_with_nothing_after_it_is_asked_for_once_more_and_the_answer_is_shown(
        string announcement, string displayLanguageTag = English, string? studiedLanguageTag = null)
    {
        var (harness, shown) = studiedLanguageTag is null
            ? await TurnAsync(displayLanguageTag, Reply(announcement), Reply(Answer))
            : await TurnForAsync(displayLanguageTag, studiedLanguageTag, Reply(announcement), Reply(Answer));
        using var _ = harness;

        shown.Should().Equal(Answer);
        harness.Coach.RunCount.Should().Be(2);
    }

    [Fact]
    public async Task The_second_call_is_for_the_same_message_and_says_what_was_wrong_with_the_first_reply()
    {
        var (harness, _) = await TurnAsync(Reply("Here are three example sentences:"), Reply(Answer));
        using var __ = harness;

        harness.Coach.Requests.Should().HaveCount(2);
        var first = harness.Coach.Requests[0];
        var second = harness.Coach.Requests[1];

        second.LearnerText.Should().Be(first.LearnerText);
        second.AgentSessionJson.Should().Be(first.AgentSessionJson,
            "the second call starts from the conversation as it was before the first reply");
        CoachInstructions.BuildTurnMessage(first).Should().NotContain("was not shown to the learner");
        CoachInstructions.BuildTurnMessage(second).Should().Contain(
            "Your first reply to this message was not shown to the learner: it said content was coming");
    }

    [Theory]
    [InlineData("차다 means to kick.")]
    [InlineData("Here are three: 공을 차요. 문을 찼어요. 세게 찼어요.")]
    [InlineData("Here's a tip: say it with 공.")]
    [InlineData("There are two readings of that word.")]
    [InlineData("I can show the following if you like. Want them?")]
    // Issue 326: a quoted sentence that itself begins with an announcing phrase is the content.
    [InlineData("In English you say \"Here is your coffee.\"")]
    [InlineData("In English you say \"Here is your coffee\".")]
    [InlineData("In English you say “Here is your coffee.”")]
    [InlineData("In English you say 'Here's your coffee.'")]
    [InlineData("In English you say ‘Here’s your coffee.’")]
    [InlineData("In English you say 'Don't worry, here is your coffee.'")]
    [InlineData("A waiter might say \"Thank you for waiting. Here is your coffee.\"")]
    [InlineData("한국어로는 \"다음은 제 차례예요\"라고 해요.", Korean)]
    [InlineData("한국어로는 「다음은 제 차례예요」라고 해요.", Korean)]
    [InlineData("한국어로는 『다음은 제 차례예요』라고 해요.", Korean)]
    // Issue 331: a sentence set off with emphasis and no quotation marks is the content too.
    [InlineData("In English you say **Here is your coffee.**")]
    [InlineData("In English you say *Here is your coffee.*")]
    [InlineData("In English you say __Here is your coffee.__")]
    [InlineData("In English you say _Here is your coffee._")]
    [InlineData("In English you say `Here is your coffee.`")]
    [InlineData("In English you say ***Here is your coffee.***")]
    [InlineData("In English you say: **Here is your coffee.**")]
    [InlineData("A waiter might say **Thank you for waiting. Here is your coffee.**")]
    [InlineData("In English you say **Here is *your* coffee.**")]
    [InlineData("In English you say **\"Here is your coffee.\"**")]
    [InlineData("In English you say **_Here is your coffee._**")]
    [InlineData("한국어로는 **다음은 제 차례예요**라고 해요.", Korean)]
    // The review of pull request 348: a comma earlier in the lead does not cut the lead off.
    [InlineData("In English, you say **Here is your coffee.**")]
    [InlineData("Sure, in English you say **Here is your coffee.**")]
    [InlineData("네, 한국어로는 **다음은 제 차례예요**라고 해요.", Korean)]
    public async Task A_reply_that_holds_what_it_says_is_shown_unchanged_and_costs_one_call(
        string reply, string displayLanguageTag = English)
    {
        var (harness, shown) = await TurnAsync(
            displayLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 330: the sentence the learner asked for, in the language studied and with no marks
    // round it, begins with a phrase that announces in that language. The reply is written in the
    // display language, and only that language's phrases are read.
    [Theory]
    [InlineData(English, "It is my turn next is 다음은 제 차례예요.")]
    [InlineData(English, "You can say it like this. 다음은 제 차례예요.")]
    [InlineData(English, "Below the title you would write 아래는 제 이름입니다.")]
    [InlineData(Korean, "영어로는 이렇게 말해요. Here is your coffee.")]
    [InlineData(Korean, "커피를 건넬 때는 here's your coffee 라고 해요.")]
    public async Task A_sentence_in_the_language_studied_given_without_marks_is_shown_unchanged_and_costs_one_call(
        string displayLanguageTag, string reply)
    {
        var (harness, shown) = await TurnAsync(
            displayLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 360: the same sentence for a learner whose display language is neither English nor
    // Korean, which is every learner whose first language is neither and who set no display
    // language. The reply is written in that language, not in the one studied, so the phrases of
    // the language studied are not read.
    [Theory]
    [InlineData(Spanish, Korean, "Puedes decirlo así. 다음은 제 차례예요.")]
    [InlineData(Spanish, Korean, "Debajo del título escribirías 아래는 제 이름입니다.")]
    [InlineData(Spanish, English, "En inglés se dice así. Here is your coffee.")]
    [InlineData(Spanish, English, "Al dar el café se dice here's your coffee.")]
    [InlineData(Japanese, Korean, "こう言えます。다음은 제 차례예요.")]
    [InlineData(Japanese, English, "英語ではこう言います。Here is your coffee.")]
    public async Task A_sentence_in_the_language_studied_is_shown_unchanged_when_the_display_language_has_no_phrases_of_its_own(
        string displayLanguageTag, string studiedLanguageTag, string reply)
    {
        var (harness, shown) = await TurnForAsync(
            displayLanguageTag, studiedLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 360, the cost of it: for such a learner an announcement written in the language
    // studied is no longer read, as for the two display languages since issue 330. The first row
    // was asked for twice until then.
    [Theory]
    [InlineData(Japanese, Korean, "다음은 예문 세 개입니다.")]
    [InlineData(Spanish, English, "Here are three example sentences that use it.")]
    public async Task An_announcement_in_the_language_studied_is_shown_as_written_when_the_display_language_has_no_phrases_of_its_own(
        string displayLanguageTag, string studiedLanguageTag, string reply)
    {
        var (harness, shown) = await TurnForAsync(
            displayLanguageTag, studiedLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 460: a complete reply in one of the five languages costs one call. It holds what it
    // announces, after a colon or in the sentences that follow; the phrase is the tail of another
    // word; the sentence that begins with the phrase is given inside quotation marks; or the
    // phrase stands in a sentence before the last, which ends with a full-width mark.
    [Theory]
    [InlineData(Spanish, "차다 significa patear.")]
    [InlineData(Spanish, "Aquí tienes un consejo: dilo con 공.")]
    [InlineData(Spanish, "Aquí tienes tres frases. 공을 차요. 문을 찼어요. 세게 찼어요.")]
    [InlineData(Spanish, "Esa frase es la continuación de la anterior.")]
    [InlineData(Spanish, "Eso significa «Aquí tienes tu café».")]
    [InlineData(Spanish, "Eso significa \"Aquí tienes tu café\".")]
    [InlineData(French, "차다 veut dire donner un coup de pied.")]
    [InlineData(French, "Voici un conseil : dites-le avec 공.")]
    [InlineData(French, "Cela veut dire « Voici votre café ».")]
    [InlineData(German, "차다 bedeutet treten.")]
    [InlineData(German, "Hier ist ein Tipp: Sag es mit 공.")]
    [InlineData(German, "Das bedeutet „Hier ist Ihr Kaffee“.")]
    [InlineData(Japanese, "차다は「蹴る」という意味です。")]
    [InlineData(Japanese, "以下は例文です：공을 차요。문을 찼어요。")]
    [InlineData(Japanese, "それは「こちらがコーヒーです」という意味です。")]
    [InlineData(Japanese, "こちらが答えです！차다は蹴るという意味です。")]
    [InlineData(Chinese, "차다的意思是踢。")]
    [InlineData(Chinese, "以下是三个例句：공을 차요。문을 찼어요。세게 찼어요。")]
    [InlineData(Chinese, "下面是答案！차다的意思是踢。")]
    [InlineData(Chinese, "例句如下吗？不是，这是一个动词。")]
    // Only the display language's own phrases are added: the other four are not read, for a
    // display language with phrases of its own or without.
    [InlineData(German, "Aquí tienes tres frases de ejemplo.")]
    [InlineData(Italian, "Aquí tienes tres frases de ejemplo.")]
    public async Task A_complete_reply_in_a_display_language_with_phrases_of_its_own_costs_one_call(
        string displayLanguageTag, string reply)
    {
        var (harness, shown) = await TurnAsync(
            displayLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 460, the review of pull request 595: 以下 after a level or a quantity is "at most",
    // and the reply is a complete answer. Read as an announcement, it was asked for again and the
    // second reply, here a blank one, was shown and stored in its place.
    [Theory]
    [InlineData(Japanese, "この表現はA2以下です。")]
    [InlineData(Japanese, "この単語はN5 以下のレベルです。")]
    [InlineData(Japanese, "答えは3文字以下です。")]
    [InlineData(Japanese, "難しさはA2か、それ以下です。")]
    [InlineData(Chinese, "这个词的难度是A2以下。")]
    [InlineData(Chinese, "这个词的难度是 A2 以下。")]
    [InlineData(Chinese, "这个词适合三级以下的学习者。")]
    [InlineData(Chinese, "这个词的难度是 **A2 以下**。")]
    public async Task A_level_or_a_quantity_given_with_the_word_for_at_most_is_shown_and_stored_as_written(
        string displayLanguageTag, string reply)
    {
        using var harness = new CoachConversationHarness();
        harness.App.Languages.Profile = new SentenceStudio.Api.Coach.Application.CoachLanguageProfile(
            TargetLanguageTag: Korean,
            DisplayLanguageTag: displayLanguageTag,
            NativeLanguageTag: displayLanguageTag);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply(reply));
        harness.Coach.Script.Enqueue(Reply(string.Empty));

        var turn = await harness.TurnAsync(conversationId, Ask);

        turn.IsOk.Should().BeTrue(turn.Detail);
        turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);

        var ledger = await harness.LedgerAsync(conversationId);
        ledger.Select(message => (message.Role, message.Payload!.Text)).Should().Equal(
            (CoachMessageRole.Learner, Ask),
            (CoachMessageRole.Coach, reply));
    }

    // Issue 330, the cost of it: an announcement written in the other language is no longer read.
    // The learner is shown it as written, which is what happened before issue 289.
    [Theory]
    [InlineData(English, "다음은 예문 세 개입니다.")]
    [InlineData(Korean, "Here are three example sentences that use it.")]
    public async Task An_announcement_that_is_not_in_the_display_language_is_shown_as_written(
        string displayLanguageTag, string reply)
    {
        var (harness, shown) = await TurnAsync(
            displayLanguageTag, Reply(reply), Reply("This second reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal(reply);
        harness.Coach.RunCount.Should().Be(1);
    }

    [Fact]
    public async Task Two_announcements_in_a_row_end_the_turn_with_the_second_shown()
    {
        var (harness, shown) = await TurnAsync(
            Reply("Here are three example sentences:"),
            Reply("Here are the three sentences you asked for:"),
            Reply("A third reply must never be asked for."));
        using var _ = harness;

        shown.Should().Equal("Here are the three sentences you asked for:");
        harness.Coach.RunCount.Should().Be(2);
    }

    [Fact]
    public async Task A_second_call_that_fails_leaves_the_first_reply_shown()
    {
        var (harness, shown) = await TurnAsync(
            Reply("Here are three example sentences:"),
            new CoachAgentTurnResult { Outcome = CoachAgentOutcome.Timeout });
        using var _ = harness;

        shown.Should().Equal("Here are three example sentences:");
        harness.Coach.RunCount.Should().Be(2);
    }

    [Fact]
    public async Task An_announcement_that_leads_answer_parts_costs_one_call()
    {
        var withParts = new CoachAgentTurnResult
        {
            Outcome = CoachAgentOutcome.Completed,
            Intent = new CoachTurnIntent
            {
                Kind = CoachIntentKind.GeneralAnswer,
                CoachMessage = "Here are three example sentences:",
                PedagogicalAnswer = new CoachPedagogicalAnswerIntent
                {
                    Topic = CoachAnswerTopic.Other,
                    Blocks =
                    [
                        new CoachAnswerBlockIntent
                        {
                            Kind = CoachAnswerBlockKind.Example,
                            Spans = [new CoachAnswerSpanIntent { Text = "공을 차요.", Language = CoachLanguageRole.Target }]
                        }
                    ]
                }
            }
        };

        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(withParts);
        harness.Coach.Script.Enqueue(Reply("This second reply must never be asked for."));

        await harness.TurnAsync(conversationId, "give me three sentences for this word");

        harness.Coach.RunCount.Should().Be(1);
    }

    // Issue 305: the same fault through the answer path. The answer path shows the parts and not
    // the message, so an answer whose one part is the announcement is an empty announcement too.

    private static CoachAnswerBlockIntent Part(CoachAnswerBlockKind kind, params (string Text, CoachLanguageRole Language)[] pieces) =>
        new()
        {
            Kind = kind,
            Spans = pieces.Select(piece => new CoachAnswerSpanIntent { Text = piece.Text, Language = piece.Language }).ToList()
        };

    private static CoachAgentTurnResult AnswerReply(
        CoachIntentKind kind, string message, params CoachAnswerBlockIntent[] parts) => new()
        {
            Outcome = CoachAgentOutcome.Completed,
            Intent = new CoachTurnIntent
            {
                Kind = kind,
                CoachMessage = message,
                PedagogicalAnswer = new CoachPedagogicalAnswerIntent { Topic = CoachAnswerTopic.Other, Blocks = [.. parts] }
            }
        };

    [Theory]
    [InlineData("Here are three example sentences:", "")]
    // The message is not shown on the answer path, so what it holds does not fill the announcement.
    [InlineData("Here are three example sentences:", "Here are three example sentences:")]
    [InlineData("Here are three Korean-only example sentences that use it without giving away the quiz choice.", "")]
    [InlineData("다음은 예문 세 개입니다.", "", Korean)]
    // The review of pull request 348, through the answer path.
    [InlineData("Sure, **Here are three example sentences.**", "")]
    [InlineData("좋아요, **다음은 예문 세 개입니다.**", "", Korean)]
    public async Task An_answer_whose_only_part_is_an_announcement_is_asked_for_once_more_and_the_answer_is_shown(
        string announcement, string message, string displayLanguageTag = English)
    {
        var (harness, shown) = await TurnAsync(
            displayLanguageTag,
            AnswerReply(CoachIntentKind.PedagogicalAnswer, message,
                Part(CoachAnswerBlockKind.Answer, (announcement, CoachLanguageRole.Display))),
            Reply(Answer));
        using var _ = harness;

        shown.Should().Equal(Answer);
        harness.Coach.RunCount.Should().Be(2);
    }

    [Fact]
    public async Task A_general_answer_with_no_message_whose_only_part_is_an_announcement_is_asked_for_once_more()
    {
        var (harness, shown) = await TurnAsync(
            AnswerReply(CoachIntentKind.GeneralAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("Here are three example sentences:", CoachLanguageRole.Display))),
            Reply(Answer));
        using var _ = harness;

        shown.Should().Equal(Answer);
        harness.Coach.RunCount.Should().Be(2);
    }

    [Fact]
    public async Task An_answer_part_that_announces_and_empty_parts_after_it_are_asked_for_once_more()
    {
        var (harness, shown) = await TurnAsync(
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("Here are three example sentences:", CoachLanguageRole.Display)),
                Part(CoachAnswerBlockKind.Example, ("  ", CoachLanguageRole.Target)),
                Part(CoachAnswerBlockKind.Example)),
            Reply(Answer));
        using var _ = harness;

        shown.Should().Equal(Answer);
        harness.Coach.RunCount.Should().Be(2);
    }

    public static TheoryData<string, CoachAgentTurnResult> AnswersThatHoldWhatTheySay => new()
    {
        {
            "one answer part that answers",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("차다 means to kick.", CoachLanguageRole.Display)))
        },
        {
            "one answer part whose later pieces are the content",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer,
                    ("Here are three example sentences:", CoachLanguageRole.Display),
                    ("공을 차요. 문을 찼어요. 세게 찼어요.", CoachLanguageRole.Target)))
        },
        {
            // The sentence the learner asked for, in the language studied, reads like an announcement.
            "one answer part that is a sentence in the language studied",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("Here is your coffee.", CoachLanguageRole.Target)))
        },
        {
            "one answer part that ends in the language studied",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer,
                    ("You can say it like this.", CoachLanguageRole.Display),
                    ("다음은 제 차례예요.", CoachLanguageRole.Target)))
        },
        {
            // Issue 330: the sentence has no marks round it and its piece is not tagged apart.
            "one answer part in the display language that ends with a sentence in the language studied",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("You can say it like this. 다음은 제 차례예요.", CoachLanguageRole.Display)))
        },
        {
            // Issue 326: the sentence is quoted inside one piece in the display language.
            "one answer part that quotes a sentence beginning with an announcing phrase",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("In English you say \"Here is your coffee.\"", CoachLanguageRole.Display)))
        },
        {
            "an announcing answer part and an example part",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Answer, ("Here are three example sentences:", CoachLanguageRole.Display)),
                Part(CoachAnswerBlockKind.Example, ("공을 차요.", CoachLanguageRole.Target)))
        },
        {
            "one part that is not the direct answer",
            AnswerReply(CoachIntentKind.PedagogicalAnswer, "",
                Part(CoachAnswerBlockKind.Example, ("공을 차요:", CoachLanguageRole.Target)))
        },
        {
            // The shape repair puts a general answer's message in front as a part of its own.
            "a general answer with a message and one announcing part",
            AnswerReply(CoachIntentKind.GeneralAnswer, "차다 means to kick.",
                Part(CoachAnswerBlockKind.Answer, ("Here are three example sentences:", CoachLanguageRole.Display)))
        }
    };

    [Theory]
    [MemberData(nameof(AnswersThatHoldWhatTheySay))]
    public async Task An_answer_with_content_or_more_than_one_part_costs_one_call(string because, CoachAgentTurnResult answer)
    {
        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(answer);
        harness.Coach.Script.Enqueue(Reply("This second reply must never be asked for."));

        await harness.TurnAsync(conversationId, "give me three sentences for this word");

        harness.Coach.RunCount.Should().Be(1, because);
    }

    [Fact]
    public async Task Both_calls_are_charged_to_the_turns_one_run()
    {
        var (harness, _) = await TurnAsync(
            Reply("Here are three example sentences:", inputTokens: 100, outputTokens: 10),
            Reply(Answer, inputTokens: 120, outputTokens: 40));
        using var __ = harness;

        var totals = await harness.App.Usage.GetDailyTotalsAsync(
            CoachConversationHarness.OwnerUserId, harness.App.DateContext.UserLocalDate);

        totals.RunCount.Should().Be(1, "the second call is part of the same run, not a second one");
        totals.InputTokens.Should().Be(220);
        totals.OutputTokens.Should().Be(50);
    }

    // ------------------------------------------------------------------ issue 306: the ledger
    //
    // The second call was only a log line, which nobody but the Captain can read and nothing
    // counts. These name the new kind and codes by their stored values, so they build against
    // the code before the change and fail there.

    private const int EmptyAnnouncementRetriedKind = 11;

    private static async Task<(IReadOnlyList<string> Shown, List<CoachOpportunitySignal> Signals)> ObservedTurnAsync(
        params CoachAgentTurnResult[] script)
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        var conversationId = await harness.CreateConversationAsync();
        foreach (var result in script)
        {
            harness.Coach.Script.Enqueue(result);
        }

        var turn = await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");

        turn.IsOk.Should().BeTrue(turn.Detail);
        return (turn.Value!.Result!.Messages.Select(message => message.Text).ToList(), recorder.Signals);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_leaves_one_counted_ledger_row_saying_the_second_reply_held_content()
    {
        // The production recorder over a real database: the row has to pass its closed-set
        // checks and be written, not only be handed to it.
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("Here are three example sentences:"));
        harness.Coach.Script.Enqueue(Reply(Answer));

        var turn = await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");

        turn.IsOk.Should().BeTrue(turn.Detail);
        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_held_content");
        row.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
        row.Surface.Should().Be(CoachOpportunitySurface.TurnOutcome);
        row.UserProfileId.Should().Be(CoachConversationHarness.OwnerUserId);
        row.OccurrenceCount.Should().Be(1);
        row.ConversationId.Should().BeNull("a counted row never names a conversation");
        row.TurnId.Should().BeNull();
        row.EvidenceMessageId.Should().BeNull();
    }

    [Fact]
    public async Task A_second_reply_that_announces_again_is_counted_under_its_own_code()
    {
        var (_, signals) = await ObservedTurnAsync(
            Reply("Here are three example sentences:"),
            Reply("Here are the three sentences you asked for:"));

        var signal = signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_reply_empty");
        signal.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
    }

    [Fact]
    public async Task A_blank_second_reply_is_counted_as_empty_not_as_content()
    {
        // The review of pull request 312: a second reply that is not an announcement was counted
        // as content whatever it held, a blank one included.
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("Here are three example sentences:"));
        harness.Coach.Script.Enqueue(Reply(""));

        var turn = await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");

        turn.IsOk.Should().BeTrue(turn.Detail);
        harness.Coach.RunCount.Should().Be(2);
        turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal(
            new[] { string.Empty }, "the second reply is the turn's reply whatever it holds");
        turn.Value.Result.WordList.Should().BeNull();
        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_empty");
    }

    [Fact]
    public async Task A_second_reply_that_announces_the_rows_a_list_tool_read_is_counted_as_content()
    {
        // The review of pull request 312: the second call ran the list tool, so the words reach
        // the learner as rows the server builds under "Here are your words:". That reply holds
        // what it announces, exactly as a first reply with rows does.
        var writeTurn = new SentenceStudio.Api.Coach.Operations.CoachWriteTurnScope();
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder, writeTurn: writeTurn);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("Here are the words in your plan:"));
        harness.Coach.Script.Enqueue(Reply("Here are your words:"));
        harness.Coach.OnRun = _ =>
        {
            if (harness.Coach.RunCount == 2)
            {
                // What get_plan_vocabulary leaves on the turn when the model calls it.
                writeTurn.ListedWords = new SentenceStudio.Api.Coach.Tools.SamTools.CoachListedWords(
                    WeakestFirst: false,
                    [
                        new SentenceStudio.Api.Coach.Tools.PlanVocabularyEntry("word-1", "차다", "to kick", 40, 2),
                        new SentenceStudio.Api.Coach.Tools.PlanVocabularyEntry("word-2", "공", "ball", null, null)
                    ]);
            }

            return Task.CompletedTask;
        };

        var turn = await harness.TurnAsync(conversationId, "show me the words in my plan");

        turn.IsOk.Should().BeTrue(turn.Detail);
        harness.Coach.RunCount.Should().Be(2);
        turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal("Here are your words:");
        turn.Value.Result.WordList!.Rows.Select(word => word.WordId).Should().Equal("word-1", "word-2");
        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_held_content");
    }

    [Fact]
    public async Task A_second_call_that_fails_is_counted_under_its_own_code()
    {
        var (_, signals) = await ObservedTurnAsync(
            Reply("Here are three example sentences:"),
            new CoachAgentTurnResult { Outcome = CoachAgentOutcome.Timeout });

        var signal = signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_call_failed");
        signal.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
    }

    [Fact]
    public async Task A_turn_with_one_call_writes_no_ledger_row()
    {
        var (shown, signals) = await ObservedTurnAsync(
            Reply("차다 means to kick."), Reply("This second reply must never be asked for."));

        shown.Should().Equal("차다 means to kick.");
        signals.Should().BeEmpty();
    }

    [Fact]
    public async Task A_ledger_that_cannot_be_written_does_not_change_the_reply_of_a_turn_asked_for_twice()
    {
        var recorder = new ThrowingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        var conversationId = await harness.CreateConversationAsync();
        harness.Coach.Script.Enqueue(Reply("Here are three example sentences:"));
        harness.Coach.Script.Enqueue(Reply(Answer));

        var turn = await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");

        turn.IsOk.Should().BeTrue(turn.Detail);
        turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal(Answer);
        recorder.Calls.Should().Be(1, "the second call was offered to the ledger, and its failure stayed there");
    }

    // ------------------------------------------------------------------ issue 333: a cancelled turn
    //
    // The cancel check sits between the second call and the place the ledger was told of it, so a
    // turn asked for twice and then cancelled was charged for two calls and counted nowhere.

    private const string Ask = "give me three Korean only sentences for this word";

    /// <summary>
    /// A turn whose model calls are scripted and whose cancel is requested while one of them
    /// runs, as a learner's cancel from another request is: it is seen at the stage boundary
    /// after the model has answered.
    /// </summary>
    private static async Task<CoachOperationResult<CoachTurnOperationDto>> CancelledTurnAsync(
        CoachConversationHarness harness, int cancelDuringCall, params CoachAgentTurnResult[] script)
    {
        var conversationId = await harness.CreateConversationAsync();
        foreach (var result in script)
        {
            harness.Coach.Script.Enqueue(result);
        }

        harness.Coach.OnRun = async _ =>
        {
            if (harness.Coach.RunCount == cancelDuringCall)
            {
                var operationId = await harness.LatestOperationIdAsync(conversationId);
                await harness.Operations.RequestCancelAsync(harness.Owner, conversationId, operationId!);
            }
        };

        return await harness.TurnAsync(conversationId, Ask);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_and_then_cancelled_is_still_counted_once()
    {
        // The production recorder over a real database, as above: the row has to be written.
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder);

        var turn = await CancelledTurnAsync(
            harness, cancelDuringCall: 2, Reply("Here are three example sentences:"), Reply(Answer));

        turn.IsOk.Should().BeTrue(turn.Detail);
        turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        harness.Coach.RunCount.Should().Be(2);
        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_held_content");
        row.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
        row.UserProfileId.Should().Be(CoachConversationHarness.OwnerUserId);
        row.OccurrenceCount.Should().Be(1);
        row.ConversationId.Should().BeNull("a counted row never names a conversation");
        row.TurnId.Should().BeNull();
    }

    [Fact]
    public async Task A_cancelled_turn_whose_second_call_failed_is_counted_under_that_code()
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);

        var turn = await CancelledTurnAsync(
            harness,
            cancelDuringCall: 2,
            Reply("Here are three example sentences:"),
            new CoachAgentTurnResult { Outcome = CoachAgentOutcome.Timeout });

        turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        var signal = recorder.Signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_call_failed");
    }

    [Fact]
    public async Task A_cancelled_turn_with_one_call_writes_no_ledger_row()
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);

        var turn = await CancelledTurnAsync(
            harness,
            cancelDuringCall: 1,
            Reply("차다 means to kick."),
            Reply("This second reply must never be asked for."));

        turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        harness.Coach.RunCount.Should().Be(1);
        recorder.Signals.Should().BeEmpty("a cancelled turn asked for once is not a gap in what the coach can do");
    }

    [Fact]
    public async Task A_ledger_that_cannot_be_written_does_not_change_how_a_cancelled_turn_ends()
    {
        // With no recorder at all, for what a cancelled turn asked for twice looks like.
        using var plain = new CoachConversationHarness();
        var expected = await CancelledTurnAsync(
            plain, cancelDuringCall: 2, Reply("Here are three example sentences:"), Reply(Answer));

        // The recorder swallows its own failures by contract; these two break that contract, one
        // with a fault and one with a cancellation, and the turn must end the same way.
        var throwing = new ThrowingCoachOpportunityRecorder();
        using var first = new CoachConversationHarness(opportunities: throwing);
        var afterAFault = await CancelledTurnAsync(
            first, cancelDuringCall: 2, Reply("Here are three example sentences:"), Reply(Answer));

        var cancelling = new CancellingCoachOpportunityRecorder();
        using var second = new CoachConversationHarness(opportunities: cancelling);
        var afterACancellation = await CancelledTurnAsync(
            second, cancelDuringCall: 2, Reply("Here are three example sentences:"), Reply(Answer));

        expected.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        foreach (var turn in new[] { afterAFault, afterACancellation })
        {
            turn.IsOk.Should().BeTrue(turn.Detail);
            turn.Status.Should().Be(expected.Status);
            turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
            turn.Value.Result.Should().BeEquivalentTo(expected.Value.Result);
        }

        throwing.Calls.Should().Be(1, "the second call was offered to the ledger, and its failure stayed there");
        cancelling.Calls.Should().Be(1);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_whose_lease_was_lost_is_counted_though_its_token_is_cancelled()
    {
        // The conversation layer's probe also says yes when the worker has lost its lease, and
        // the turn's token is the lease's, so it is cancelled by then. The two calls are charged
        // without a token; the count goes with the charge.
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder);
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        (await ledger.RowsAsync()).Should().BeEmpty();
        harness.Coach.Script.Enqueue(Reply("Here are three example sentences:"));
        harness.Coach.Script.Enqueue(Reply(Answer));
        using var lease = new CancellationTokenSource();

        var turn = await harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = Ask },
            new CoachTurnExecutionContext
            {
                BypassProcessIdempotency = true,
                IsCancelRequested = _ =>
                {
                    lease.Cancel();
                    return new ValueTask<bool>(true);
                }
            },
            lease.Token);

        turn.Status.Should().Be(CoachOperationStatus.RunCancelled);
        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_held_content");
    }

    // ------------------------------------------------------------------ issue 369: a turn that throws
    //
    // Both calls are charged as soon as the second one returns, and the ledger was told of it
    // only where a turn ends in a result: at the end of a completed turn and on the cancel
    // branch. A turn that threw between the charge and those two places was counted nowhere.

    /// <summary>
    /// A turn asked for twice, run straight through the session service as the conversation
    /// layer runs it, with its cancel probe scripted. Returns the call, not its result: these
    /// turns end in an exception.
    /// </summary>
    private static async Task<Func<Task>> TurnAskedForTwiceAsync(
        CoachConversationHarness harness,
        CancellationTokenSource caller,
        CoachAgentTurnResult second,
        Func<CancellationToken, ValueTask<bool>> cancelProbe)
    {
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        harness.Coach.Script.Enqueue(Reply("Here are three example sentences:", inputTokens: 100, outputTokens: 10));
        harness.Coach.Script.Enqueue(second);

        return () => harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = Ask },
            new CoachTurnExecutionContext { BypassProcessIdempotency = true, IsCancelRequested = cancelProbe },
            caller.Token);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_is_counted_once_when_its_cancel_check_throws()
    {
        // The caller goes away during the second call, with no cancel requested and no lease
        // lost. The runner answers Cancelled for that call, so it ended failed and the first
        // call is charged; the conversation layer's probe then reads the operation with the
        // cancelled token, and that read throws out of the turn.
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness,
            caller,
            new CoachAgentTurnResult { Outcome = CoachAgentOutcome.Cancelled },
            token =>
            {
                token.ThrowIfCancellationRequested();
                return new ValueTask<bool>(false);
            });
        recorder.Signals.Should().BeEmpty("the turn that set the conversation up was asked for once");
        var callsBefore = harness.Coach.RunCount;
        harness.Coach.OnRun = _ =>
        {
            if (harness.Coach.RunCount == callsBefore + 2)
            {
                caller.Cancel();
            }

            return Task.CompletedTask;
        };

        await turn.Should().ThrowAsync<OperationCanceledException>();

        harness.Coach.RunCount.Should().Be(callsBefore + 2);
        var signal = recorder.Signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_call_failed");
        signal.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_is_counted_once_when_it_fails_while_it_is_reduced()
    {
        // No cancel was requested, so the probe says no; the caller goes away as it answers, and
        // the reducer's first write with the turn's token throws.
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness,
            caller,
            Reply(Answer, inputTokens: 120, outputTokens: 40),
            _ =>
            {
                caller.Cancel();
                return new ValueTask<bool>(false);
            });
        recorder.Signals.Should().BeEmpty("the turn that set the conversation up was asked for once");
        var callsBefore = harness.Coach.RunCount;

        await turn.Should().ThrowAsync<OperationCanceledException>();

        harness.Coach.RunCount.Should().Be(callsBefore + 2);
        var signal = recorder.Signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_reply_held_content");
        signal.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
    }

    [Fact]
    public async Task A_ledger_that_cannot_be_written_does_not_stop_the_charge_for_both_calls()
    {
        // The row is offered to the ledger before the two calls are charged, so a recorder that
        // breaks its contract, with a fault or with a cancellation, must cost the charge nothing.
        var throwing = new ThrowingCoachOpportunityRecorder();
        var cancelling = new CancellingCoachOpportunityRecorder();
        foreach (var recorder in new ICoachOpportunityRecorder[] { throwing, cancelling })
        {
            using var harness = new CoachConversationHarness(opportunities: recorder);
            var conversationId = await harness.CreateConversationAsync();
            harness.Coach.Script.Enqueue(Reply("Here are three example sentences:", inputTokens: 100, outputTokens: 10));
            harness.Coach.Script.Enqueue(Reply(Answer, inputTokens: 120, outputTokens: 40));

            var turn = await harness.TurnAsync(conversationId, Ask);

            turn.IsOk.Should().BeTrue(turn.Detail);
            turn.Value!.Result!.Messages.Select(message => message.Text).Should().Equal(Answer);
            var totals = await harness.App.Usage.GetDailyTotalsAsync(
                CoachConversationHarness.OwnerUserId, harness.App.DateContext.UserLocalDate);
            totals.RunCount.Should().Be(1);
            totals.InputTokens.Should().Be(220);
            totals.OutputTokens.Should().Be(50);
        }

        throwing.Calls.Should().Be(1);
        cancelling.Calls.Should().Be(1);
    }

    // ------------------------------------------------------------------ issue 468: a throw before the charge
    //
    // The charge came only after the reply had been checked for an empty announcement and the
    // second call that check asks for had returned. Both read with the turn's token, so a caller
    // that went away then made the read throw out of the turn with the charge still ahead of it.
    // The scripted coach raises OnRun after the turn's own read of the learner's languages, so
    // the next read is the check of the reply that call returns.

    private static async Task<(long Runs, long InputTokens, long OutputTokens)> ChargedAsync(CoachConversationHarness harness)
    {
        var totals = await harness.App.Usage.GetDailyTotalsAsync(
            CoachConversationHarness.OwnerUserId, harness.App.DateContext.UserLocalDate);
        return (totals.RunCount, totals.InputTokens, totals.OutputTokens);
    }

    [Fact]
    public async Task The_first_call_is_charged_when_the_check_of_its_reply_throws()
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness, caller, Reply("This second reply must never be asked for."), _ => new ValueTask<bool>(false));
        var before = await ChargedAsync(harness);
        var callsBefore = harness.Coach.RunCount;
        harness.Coach.OnRun = _ =>
        {
            harness.App.Languages.ThrowOnNextResolve = new OperationCanceledException();
            return Task.CompletedTask;
        };

        await turn.Should().ThrowAsync<OperationCanceledException>();

        harness.Coach.RunCount.Should().Be(callsBefore + 1, "the check of the first reply threw");
        var after = await ChargedAsync(harness);
        (after.Runs - before.Runs).Should().Be(1, "the model was called, so the run is charged");
        (after.InputTokens - before.InputTokens).Should().Be(100);
        (after.OutputTokens - before.OutputTokens).Should().Be(10);
        recorder.Signals.Should().BeEmpty("the turn was asked for once");
    }

    [Fact]
    public async Task Both_calls_are_charged_and_counted_once_when_the_check_of_the_second_reply_throws()
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness,
            caller,
            Reply("Here are three example sentences:", inputTokens: 120, outputTokens: 40),
            _ => new ValueTask<bool>(false));
        var before = await ChargedAsync(harness);
        var callsBefore = harness.Coach.RunCount;
        harness.Coach.OnRun = _ =>
        {
            if (harness.Coach.RunCount == callsBefore + 2)
            {
                harness.App.Languages.ThrowOnNextResolve = new OperationCanceledException();
            }

            return Task.CompletedTask;
        };

        await turn.Should().ThrowAsync<OperationCanceledException>();

        harness.Coach.RunCount.Should().Be(callsBefore + 2);
        var after = await ChargedAsync(harness);
        (after.Runs - before.Runs).Should().Be(1, "the second call is part of the same run");
        (after.InputTokens - before.InputTokens).Should().Be(220);
        (after.OutputTokens - before.OutputTokens).Should().Be(50);
        var signal = recorder.Signals.Should().ContainSingle().Subject;
        ((int)signal.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        signal.CapabilityCode.Should().Be("empty_announcement_second_reply_unchecked");
        signal.Disposition.Should().Be(CoachOpportunityDisposition.AggregateOnly);
    }

    [Fact]
    public async Task A_second_reply_that_was_never_checked_is_written_by_the_real_ledger_under_its_own_code()
    {
        // The production recorder over a real database: the code has to pass its closed-set
        // check and be written, not only be handed to it.
        using var ledger = new CoachOpportunityHarness(userProfileId: CoachConversationHarness.OwnerUserId);
        using var harness = new CoachConversationHarness(opportunities: ledger.Recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness, caller, Reply("Here are three example sentences:"), _ => new ValueTask<bool>(false));
        (await ledger.RowsAsync()).Should().BeEmpty();
        var callsBefore = harness.Coach.RunCount;
        harness.Coach.OnRun = _ =>
        {
            if (harness.Coach.RunCount == callsBefore + 2)
            {
                harness.App.Languages.ThrowOnNextResolve = new OperationCanceledException();
            }

            return Task.CompletedTask;
        };

        await turn.Should().ThrowAsync<OperationCanceledException>();

        var row = (await ledger.RowsAsync()).Should().ContainSingle().Subject;
        ((int)row.Kind).Should().Be(EmptyAnnouncementRetriedKind);
        row.CapabilityCode.Should().Be("empty_announcement_second_reply_unchecked");
    }

    [Fact]
    public async Task A_fault_that_is_not_a_cancellation_is_charged_the_same_and_still_ends_the_turn()
    {
        var recorder = new RecordingCoachOpportunityRecorder();
        using var harness = new CoachConversationHarness(opportunities: recorder);
        using var caller = new CancellationTokenSource();
        var turn = await TurnAskedForTwiceAsync(
            harness, caller, Reply("This second reply must never be asked for."), _ => new ValueTask<bool>(false));
        var before = await ChargedAsync(harness);
        harness.Coach.OnRun = _ =>
        {
            harness.App.Languages.ThrowOnNextResolve = new InvalidOperationException("the read failed");
            return Task.CompletedTask;
        };

        await turn.Should().ThrowAsync<InvalidOperationException>();

        var after = await ChargedAsync(harness);
        (after.Runs - before.Runs).Should().Be(1);
        (after.InputTokens - before.InputTokens).Should().Be(100);
        (after.OutputTokens - before.OutputTokens).Should().Be(10);
    }
}
