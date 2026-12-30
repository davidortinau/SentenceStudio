using System.Globalization;
using System.Resources;
using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class DailyReviewFinishTests : IDisposable
{
    private static readonly DateOnly Today = new(2030, 3, 12); // a Tuesday
    private static readonly DateTime Now = new(2030, 3, 12, 15, 0, 0, DateTimeKind.Utc);
    private static readonly ResourceManager Resources = new("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
    private static readonly DailyReviewWordInfo Choose = new("choose", "고르다", "to choose", "verb", Misses: 2);
    private static readonly DailyReviewWordInfo Plan = new("plan", "계획", "plan", "noun", Misses: 1);

    private readonly CultureInfo _before = CultureInfo.CurrentCulture;
    private readonly DailyReviewText _text = new(key => Resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);

    public DailyReviewFinishTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _before;

    private static DailyReviewWordInfo Returning(string id, string target, string meaning, string kind = "noun", string? missed = null,
        DailyReviewEarlier? earlier = null) => new(id, target, meaning, kind)
    {
        Earlier = earlier ?? new(new(2030, 3, 10), new(2030, 3, 10), 11000),
        Row = new DailyReviewWord
        {
            Id = "row-" + id, UserProfileId = "me", VocabularyWordId = id, Language = "Korean", SourceDay = "2030-03-09", PickedOn = "2030-03-10",
            MissedStep = missed, NextVisitOn = "2030-03-12", CreatedAt = Now, UpdatedAt = Now,
        },
    };

    private static DailyReviewSession Begin(DailyReviewWordInfo[] returning, params DailyReviewWordInfo[] candidates)
    {
        var session = DailyReviewSession.Create(new("me", "Korean", "English", Today, Today.AddDays(-1), [.. returning], [.. candidates],
        [
            Choose, Plan, new("walk", "걷다", "to walk", "verb"), new("learn", "배우다", "to learn", "verb"), new("send", "보내다", "to send", "verb"),
            new("cup", "컵", "cup", "noun"), new("weather", "날씨", "weather", "noun"),
        ], []));
        session.Begin().Should().BeTrue();
        return session;
    }

    /// <summary>Goes through the whole session; <paramref name="wrong"/> says which steps are missed, and with what.</summary>
    private static DailyReviewSession Through(DailyReviewSession session, Func<DailyReviewStep, string?> wrong, int ms = 4000)
    {
        while (session.Current is { } step)
        {
            var miss = wrong(step);
            switch (step.Kind)
            {
                case DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Say or DailyReviewStepKind.Offer: break;
                case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm:
                    if (miss is "") session.DontKnow(ms, Now);
                    else session.Type(miss ?? step.Answers[0], ms, Now);
                    if (miss is not null) session.Type(step.Answers[0], ms, Now);
                    break;
                case DailyReviewStepKind.SpotForms:
                    for (var i = 0; i < step.Options.Length; i++)
                        if (step.Options[i].IsRight == miss is null)
                            session.Toggle(i);
                    session.CheckForms(ms, Now);
                    break;
                case DailyReviewStepKind.Sentence: session.Sentence("문장", miss is null, null, null, ms, Now); break;
                default: session.Choose(step.Options.Select((option, i) => (option, i)).First(x => x.option.IsRight == miss is null).i, ms, Now); break;
            }
            session.Next(Now).Should().NotBeNull();
        }
        session.State.Finished.Should().BeTrue();
        return session;
    }

    private DailyReviewFinish Finish(DailyReviewSession session, params DailyReviewWordFacts[] known) => DailyReviewFinishing.Make(_text, session, known);

    private static string Row(DailyReviewFinishRow row) => $"{row.Label}: {string.Concat(row.Cells.Select(cell => cell.Differs ? $"[{cell.Text}]" : cell.Text))}";

    [Fact]
    public void AFormMissedEarlierIsTypedInTheMix_AndPutRightItIsTheHeadline()
    {
        var session = Through(Begin([], Choose), step => step switch
        {
            { Kind: DailyReviewStepKind.MeaningForm } => "wrong",
            { Kind: DailyReviewStepKind.TypeForm, Form: KoreanForm.PolitePresent, Stage: DailyReviewStage.New } => "고라요",
            _ => null,
        });
        session.State.Steps[^1].Should().Match<DailyReviewStep>(step => step.Kind == DailyReviewStepKind.TypeForm
            && step.Stage == DailyReviewStage.Mix && step.Form == KoreanForm.PolitePresent && !step.IsRepair);

        var finish = Finish(session, new("k1", "모르다", "to not know", "verb", null, LexicalUnitType.Word, true), new("k2", "듣다", "to listen", "verb", null, LexicalUnitType.Word, true));

        finish.Headline.Should().Be("You fixed 골라요 today");
        finish.Feedback.Should().Be("You wrote 고라요 first. A few minutes later, in the mix, you wrote 골라요 with no help.");
        finish.Next.Should().Be("Before 아 or 어, 르 loses its ㅡ and a second ㄹ appears.");
        (finish.SameWord, finish.SameForm).Should().Be(("모르다", "몰라요"));
        finish.Words.Single().Rows.Select(Row).Should().Equal("First try: [고]라요", "In the mix: [골]라요");
        finish.Words.Single().When.Should().Be("Back tomorrow");
        finish.Facts.Should().Contain("wrong, answered \"고라요\"").And.NotContain("loses its", "grammar is never left to AI");
    }

    [Fact]
    public void AWordThatWasNotMissedInAForm_IsChosenInTheMixAsBefore()
    {
        var session = Through(Begin([], Choose), _ => null);
        session.State.Steps[^1].Kind.Should().Be(DailyReviewStepKind.MixMeaning);
        var finish = Finish(session);
        finish.Headline.Should().Be("고르다 went well today");
        finish.SameWord.Should().BeNull("the learner knows no word like it");
        finish.Next.Should().Contain("use 고르다 in one more sentence");
    }

    [Theory]
    [InlineData(4000, "4 seconds. On Sunday it took 11.")]
    [InlineData(9000, null)]
    public void AWordRecalledSaysAfterHowLong_AndItsSpeedOnlyWhenClearlyFaster(int ms, string? speed)
    {
        var finish = Finish(Through(Begin([Returning("forget", "잊다", "to forget", "verb")]), _ => null, ms));

        finish.Headline.Should().Be("You remembered 잊다 after 2 days");
        finish.Words.Single().Should().Match<DailyReviewFinishWord>(word => word.Speed == speed && word.When == "Back Friday");
        Row(finish.Words.Single().Rows.Single()).Should().Be("Today: [잊][다]");
    }

    [Fact]
    public void TheirSpeedIsNotSaid_WhenTheLastTimeWasNotRightOrIsNotKnown()
    {
        var finish = Finish(Through(Begin([Returning("forget", "잊다", "to forget", "verb", earlier: new(new(2030, 3, 11)))]), _ => null, 1000));
        finish.Headline.Should().Be("You remembered 잊다 after 1 day");
        finish.Words.Single().Speed.Should().BeNull();
    }

    [Fact]
    public void AllMissed_SaysTheyNeedAnotherDay_ForOneTwoAndMore()
    {
        DailyReviewWordInfo[] returning = [Returning("forget", "잊다", "to forget", "verb"), Returning("trip", "여행", "trip"), Returning("market", "시장", "market"),
            Returning("sea", "바다", "sea")];
        static string? All(DailyReviewStep step) => step.Kind is DailyReviewStepKind.Recall ? "틀려" : "x";
        Finish(Through(Begin([returning[0]]), All)).Headline.Should().Be("잊다 needs another day");
        Finish(Through(Begin([.. returning.Take(2)]), All)).Headline.Should().Be("Both words need another day");
        var four = Finish(Through(Begin(returning), All));
        four.Headline.Should().Be("4 words need another day");
        (four.Words.Length, four.More).Should().Be((3, 1));
        four.Words.Should().OnlyContain(word => word.When == "Back tomorrow");
    }

    [Fact]
    public void ThePartMissedLastTimeAndRightNow_IsSaidSo()
    {
        var finish = Finish(Through(Begin([Returning("trip", "여행", "trip", missed: "Sentence")]), _ => null));
        finish.Headline.Should().Be("You got 여행 this time");
    }

    [Fact]
    public void AWordWithAllItsVisitsDone_HasNoReturnDate()
    {
        var word = Returning("trip", "여행", "trip");
        word.Row!.VisitsDone = 2;
        var finish = Finish(Through(Begin([word]), _ => null));
        finish.Words.Single().When.Should().Be("The Vocabulary Quiz takes over");
        finish.Next.Should().Be("Use 여행 in one more sentence of your own today.", "it does not come back");
    }

    [Fact]
    public void ConjugationAndTheQuickPassSayWhatHappenedInThem()
    {
        var material = new DailyReviewMaterial("me", "Korean", "English", Today, null, [], [], [Choose, new("walk", "걷다", "to walk", "verb"), new("cup", "컵", "cup", "noun")], [Choose, Plan]);
        Finish(Through(DailyReviewSession.CreateConjugation(material, 0)!, _ => null)).Headline.Should().Be("You got every form right");
        var missed = Finish(Through(DailyReviewSession.CreateConjugation(material, 0)!, step => step is { Kind: DailyReviewStepKind.TypeForm, WordId: "choose", Form: KoreanForm.PolitePresent } ? "고라요" : null));
        missed.Headline.Should().Be("골라요 needs another look");
        missed.Feedback.Should().Be("You wrote 고라요; the answer is 골라요.");
        missed.Next.Should().StartWith("Before 아 or 어");
    }

    [Theory]
    [InlineData("You wrote 고라요 first, then got 골라요 on your own. Catching your own slip is how it sticks.", true, true)]
    [InlineData("You fixed 골라요 on your own a few minutes later. That is how it sticks.", false, false)]
    [InlineData("You were close with 고라요, so your ear is on it already. Tomorrow starts from there.", false, true)]
    [InlineData("You have mastered 골라요. Great work today, keep going like this!", true, false)]
    [InlineData("You wrote 골라서 very well today, so keep going like this!", true, false)]
    [InlineData("You wrote 골라요, because 르 drops its ㅡ before 아 and 어.", true, false)]
    [InlineData("Good!", true, false)]
    [InlineData("", true, false)]
    public void LinesThatClaimMoreThanHappened_OrExplainGrammar_AreNotUsed(string answer, bool putRight, bool used) =>
        (DailyReviewNotes.Read(answer, new("", null, null, [], 0, null, null, "고라요 골라요", putRight), noteIsKorean: false) is not null).Should().Be(used);

    [Theory]
    [InlineData("처음엔 \"고라요\"라고 썼다가 끝에서 \"골라요\"로 스스로 고쳤어요. 그 감각으로 내일도 이어 가요.", true)]
    [InlineData("You wrote 고라요 first, then got 골라요 on your own.", false)]
    [InlineData("오늘 \"골라서\"를 잘 썼어요. 그 감각으로 내일도 이어 가요.", false)]
    public void KoreanLinesAreCheckedByWhatTheyQuote(string answer, bool used) =>
        (DailyReviewNotes.Read(answer, new("", null, null, [], 0, null, null, "고라요 골라요", true), noteIsKorean: true) is not null).Should().Be(used);

    [Fact]
    public void TheNewWordCanBeSwappedAtItsFirstQuestion_AndNotAfterItsAnswer()
    {
        var session = Begin([Returning("trip", "여행", "trip")], Choose, Plan);
        session.CanSwap.Should().BeFalse("a returning word comes first");
        while (session.Current!.Stage == DailyReviewStage.Returning)
        {
            session.DontKnow(1, Now);
            if (session.Answer.MustRetype) session.Type(session.Current.Answers[0], 1, Now);
            session.Next(Now);
        }
        session.CanSwap.Should().BeTrue();
        session.Swap("plan").Should().BeTrue();
        session.Current!.WordId.Should().Be("plan");
        session.State.Steps.Should().NotContain(step => step.WordId == "choose");
        session.CanSwap.Should().BeTrue("and back again");
        session.DontKnow(1, Now);
        session.CanSwap.Should().BeFalse();
        session.Swap("choose").Should().BeFalse();
    }

    [Fact]
    public void AWordMissedInTheMixDidNotGoWell()
    {
        var finish = Finish(Through(Begin([], Choose), step => step.Stage == DailyReviewStage.Mix ? "x" : null));
        finish.Headline.Should().Be("고르다 needs another day");
    }

    [Theory]
    [InlineData("봤어요")]
    [InlineData("보았어요")]
    public void AFormPutRightInEitherSpellingIsFixed_AsItWasWritten(string mix)
    {
        var session = Begin([], new DailyReviewWordInfo("see", "보다", "to see", "verb"));
        var mixed = false;
        while (session.Current is { } step)
        {
            if (step is { Kind: DailyReviewStepKind.TypeForm, Form: KoreanForm.PolitePast })
            {
                mixed |= step.Stage == DailyReviewStage.Mix;
                session.Type(step.Stage == DailyReviewStage.Mix ? mix : "보았서요", 1, Now);
                session.Type("보았어요", 1, Now);
            }
            else if (step.Kind == DailyReviewStepKind.MeaningForm)
                session.DontKnow(1, Now);
            else if (step.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm)
                session.Type(step.Answers[0], 1, Now);
            else if (step.Kind == DailyReviewStepKind.Sentence)
                session.Sentence("영화를 봤어요", true, null, null, 1, Now);
            else if (step.Kind == DailyReviewStepKind.SpotForms || !step.Options.IsEmpty)
                session.DontKnow(1, Now);
            session.Next(Now).Should().NotBeNull();
        }
        mixed.Should().BeTrue();
        var finish = Finish(session);
        finish.Headline.Should().Be($"You fixed {mix} today");
        var row = finish.Words.Single(word => word.Word == "보다").Rows.Single(row => row.Label == "In the mix");
        string.Concat(row.Cells.Select(cell => cell.Text)).Should().Be(mix);
        row.Spoken.Should().Be($"You wrote {mix}.");
    }

    [Fact]
    public void ARuleIsNotGivenForAMistakeItDoesNotExplain()
    {
        var finish = Finish(Through(Begin([], Choose), step => step switch
        {
            { Kind: DailyReviewStepKind.MeaningForm } => "x",
            { Kind: DailyReviewStepKind.TypeForm, Form: KoreanForm.PolitePast, Stage: DailyReviewStage.New } => "골랐요",
            _ => null,
        }));
        finish.Next.Should().NotContain("loses its");
    }

    [Fact]
    public void TheHeadlineIsTheSameWhenTheFinishedSessionIsOpenedAgain()
    {
        var word = Returning("trip", "여행", "trip", missed: "Sentence");
        var session = Through(Begin([word]), _ => null);
        var settled = word.Row!;
        DailyReviewRules.SettleVisit(settled, Today, [], Now);
        var again = DailyReviewSession.Resume(new("me", "Korean", "English", Today, null, [word with { Row = settled }], [], [], []), session.State);
        Finish(again).Headline.Should().Be("You got 여행 this time");
    }

    [Fact]
    public void WithSeveralFormsMissed_TheOneThatChangesLeadsAndIsAskedAgain()
    {
        static string? Forms(DailyReviewStep step) => step.Kind == DailyReviewStepKind.MeaningForm ? "x" : step.Kind == DailyReviewStepKind.TypeForm && step.Stage != DailyReviewStage.Mix ? "" : null;
        var session = Through(Begin([], Choose), Forms);
        session.State.Steps[^1].Form.Should().Be(KoreanForm.PolitePresent, "고르면 keeps the stem and 골라요 does not");
        Finish(session).Headline.Should().Be("You fixed 골라요 today");
        var round = Through(DailyReviewSession.CreateConjugation(new("me", "Korean", "English", Today, null, [], [], [Choose], []), 0)!, Forms);
        Finish(round).Headline.Should().Be("골라요 needs another look");
    }

    [Theory]
    [InlineData("DailyReview_Fixed", "골라요", "오늘 골라요를 바로잡았어요")]
    [InlineData("DailyReview_WentWell", "계획", "오늘 계획은 잘했어요")]
    [InlineData("DailyReview_TryUsing", "길", "다시 나오기 전에 길로 문장을 하나 더 만들어 보세요.")]
    [InlineData("DailyReview_TryUsing", "계획", "다시 나오기 전에 계획으로 문장을 하나 더 만들어 보세요.")]
    [InlineData("DailyReview_ShouldBe", "골라요", "골라요가 맞아요")]
    [InlineData("DailyReview_Fixed", "coffee", "오늘 coffee을(를) 바로잡았어요")]
    public void KoreanTextSettlesItsParticles(string key, string word, string expected) =>
        new DailyReviewText(name => Resources.GetString(name, CultureInfo.GetCultureInfo("ko"))!).Format(key, word).Should().Be(expected);

    [Fact]
    public void TheStartNamesNoWord_AndSaysWhatComesFirst()
    {
        DailyReviewStart Start(DailyReviewWordInfo[] returning, params DailyReviewWordInfo[] candidates) => _text.Start(DailyReviewSession.Create(new("me", "Korean", "English",
            Today, null, [.. returning], [.. candidates], [], [])), 9, "Korean", resuming: false);
        var both = Start([Returning("trip", "여행", "trip")], Choose, Plan);
        both.Should().Match<DailyReviewStart>(start => start.Title == "First, check 1 word you missed before" && start.Body == "You see the meaning and type the Korean.");
        both.After.Should().Equal(new("Then", "Work on 1 word from your last plan", "You missed it 2 times."), new DailyReviewStartPart("Last", "A quick mix of both words"));
        Start([Returning("trip", "여행", "trip"), Returning("sea", "바다", "sea")]).Title.Should().Be("Check 2 words you missed before");
        Start([Returning("trip", "여행", "trip", missed: "Sentence")]).Body.Should().Be("You repeat only the part you missed.");
        Start([], Choose).Title.Should().Be("Work on 1 word you missed");

        var begun = Begin([Returning("trip", "여행", "trip")], Choose);
        var resume = _text.Start(begun, 9, "Korean", resuming: true);
        (resume.Title, resume.Button).Should().Be(("Pick up where you left off", "Continue"));
        resume.After.Select(part => part.Label).Should().Equal("Still to do", "Then", "Last");
        resume.After.Select(part => part.Title).Should().Equal("1 word you missed before", "The new word", "A quick mix of both words");
    }
}
