using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class DailyReviewSessionTests
{
    private static readonly DateOnly Today = new(2030, 3, 10);
    private static readonly DateTime Now = new(2030, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static readonly DailyReviewWordInfo Listen = new("listen", "듣다", "to listen", "verb", Misses: 2);
    private static readonly DailyReviewWordInfo Promise = new("promise", "약속", "plan, promise", "noun", Misses: 1);
    private static readonly DailyReviewWordInfo Borrow = new("borrow", "빌리다", "to borrow", "verb", Misses: 1);

    private static DailyReviewWordInfo Returning(string id, string target, string meaning, int visits = 0, string? missed = null,
        bool missedForm = false, string kind = "noun") => new(id, target, meaning, kind)
    {
        MissedForm = missedForm,
        Row = new DailyReviewWord
        {
            Id = "row-" + id, UserProfileId = "me", VocabularyWordId = id, Language = "Korean", SourceDay = "2030-03-08",
            PickedOn = "2030-03-09", VisitsDone = visits, MissedStep = missed, NextVisitOn = "2030-03-10", CreatedAt = Now, UpdatedAt = Now,
        },
    };

    private static DailyReviewMaterial Material(DailyReviewWordInfo[]? returning = null, DailyReviewWordInfo[]? candidates = null,
        DailyReviewWordInfo[]? misses = null) => new("me", "Korean", "English", Today, Today.AddDays(-1),
        [.. returning ?? []], [.. candidates ?? []],
        [
            Listen, Promise, Borrow, new("lift", "들다", "to lift", "verb"), new("speak", "말하다", "to speak", "verb"),
            new("read", "읽다", "to read", "verb"), new("win", "이기다", "to win", "verb"), new("cup", "컵", "cup", "noun"),
            new("weather", "날씨", "weather", "noun"), new("vow", "맹세", "promise, vow", "noun"), new("fast", "속도", "speed", "noun"),
        ], [.. misses ?? []]);

    /// <summary>Answers the step on screen, right or wrong, and goes on.</summary>
    private static DailyReviewSave Answer(DailyReviewSession session, bool right = true)
    {
        var step = session.Current!;
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Say or DailyReviewStepKind.Offer: break;
            case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm:
                session.Type(right ? step.Answers[0] : "틀린답이에요", 900, Now).Should().BeTrue();
                if (!right)
                {
                    session.CanGoOn.Should().BeFalse("the right answer is typed once first");
                    session.Type("또", 100, Now).Should().BeFalse();
                    session.Type(step.Answers[0], 100, Now).Should().BeTrue();
                }
                break;
            case DailyReviewStepKind.SpotForms:
                for (var i = 0; i < step.Options.Length; i++)
                    if (step.Options[i].IsRight && (right || i > 0) || !right && i == 0)
                        session.Toggle(i);
                session.CheckForms(900, Now).Should().BeTrue();
                break;
            case DailyReviewStepKind.Sentence:
                session.Sentence("문장이에요.", right, "why", "model", 900, Now).Should().BeTrue();
                break;
            default:
                session.Choose(step.Options.Select((option, i) => (option, i)).First(x => x.option.IsRight == right).i, 900, Now).Should().BeTrue();
                break;
        }
        return session.Next(Now)!;
    }

    private static List<DailyReviewStepKind> Kinds(DailyReviewSession session) => [.. session.State.Steps.Select(step => step.Kind)];

    [Fact]
    public void AWordVisitedAlreadyTodayIsNotVisitedTwice_WhenAnOlderSaveIsTakenUpAgain()
    {
        var word = Returning("weather", "날씨", "weather");
        var begun = DailyReviewSession.Create(Material([word]));
        begun.Begin();
        var older = begun.State;
        var visited = word.Row!;
        DailyReviewRules.SettleVisit(visited, Today, [], Now);

        var again = DailyReviewSession.Resume(Material([word with { Row = visited }]), older);
        DailyReviewSave? settled = null;
        while (!again.State.Finished && settled?.State.Outcomes.Length is not 1)
            settled = Answer(again);

        settled!.Word.Should().BeNull();
        settled.State.Outcomes.Single().NextVisitOn.Should().Be("2030-03-13", "the visit made on the other device stands");
    }

    [Fact]
    public void TheFurtherSaveOfASessionIsKept_WhicheverWasLater()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")], [Listen]));
        session.Begin();
        var begun = session.State;
        var further = Answer(session).State;
        var key = DailyReviewSessionRows.LaunchKey("Korean", further.Day, quickPass: false);

        DailyReviewSessionRows.SentIsFurther(begun.ToJson(), further.ToJson(), "me", key).Should().BeTrue();
        DailyReviewSessionRows.SentIsFurther(further.ToJson(), begun.ToJson(), "me", key).Should().BeFalse();
        DailyReviewSessionRows.SentIsFurther(begun.ToJson(), begun.ToJson(), "me", key).Should().BeNull();
        DailyReviewSessionRows.SentIsFurther(begun.ToJson(), "{}", "me", key).Should().BeNull();
    }

    [Fact]
    public void ASessionSavedBeforeAnswersWereKeptGoesOn()
    {
        var material = Material([Returning("weather", "날씨", "weather")]);
        var session = DailyReviewSession.Create(material);
        session.Begin();
        var json = System.Text.RegularExpressions.Regex.Replace(session.State.ToJson(), ",\"given\":\\[\\]", string.Empty);
        json.Should().NotContain("given");

        var state = DailyReviewState.Read(json, "me", session.State.Day)!;
        state.Given.IsDefault.Should().BeFalse();
        var resumed = DailyReviewSession.Resume(material, state);
        while (!resumed.State.Finished)
            Answer(resumed);
        resumed.State.Given.Should().NotBeEmpty();
    }

    [Fact]
    public void ReturningWordsComeFirst_ThenThePick_ThenTheOffer_ThenAMixOfEveryWord()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")], [Listen, Promise, Borrow]));
        session.State.PickWordId.Should().Be("listen");
        session.Current.Should().BeNull("the start screen comes first");

        session.Begin().Should().BeTrue();

        Kinds(session).Should().Equal(DailyReviewStepKind.Recall, DailyReviewStepKind.Sentence,
            DailyReviewStepKind.Meaning, DailyReviewStepKind.MeaningForm, DailyReviewStepKind.Recall, DailyReviewStepKind.Say,
            DailyReviewStepKind.Sentence, DailyReviewStepKind.Offer);
        while (session.Current!.Kind != DailyReviewStepKind.Offer)
            Answer(session);
        Answer(session);
        session.State.Steps.Where(step => step.Stage == DailyReviewStage.Mix).Select(step => step.WordId)
            .Should().BeEquivalentTo(["weather", "listen"]);
        Answer(session);
        Answer(session);

        session.State.Finished.Should().BeTrue();
        session.Current.Should().BeNull();
        session.State.Outcomes.Select(o => (o.WordId, o.Kind, o.NextVisitOn)).Should().Equal(
            ("weather", DailyReviewOutcomeKind.NextVisit, "2030-03-13"), ("listen", DailyReviewOutcomeKind.NewPick, "2030-03-11"));
    }

    [Fact]
    public void FormStepsComeOnlyWhenTheFormIsTheTrouble()
    {
        var session = DailyReviewSession.Create(Material(candidates: [Listen]));
        session.Begin();
        Answer(session);
        session.Current!.Prompt.Should().Be("들었어요");
        session.Current.Options.Should().NotContain(option => option.Text == "to lift", "들었어요 is a form of 들다 too");

        Answer(session, right: false);

        Kinds(session).Skip(2).Take(6).Should().Equal(DailyReviewStepKind.WhatChanged, DailyReviewStepKind.SpotForms,
            DailyReviewStepKind.TypeForm, DailyReviewStepKind.TypeForm, DailyReviewStepKind.TypeForm, DailyReviewStepKind.Recall);
        var changed = session.Current!;
        changed.StemClass.Should().Be(KoreanStemClass.Digeut);
        changed.Rows.Should().Equal(new("듣고", false, "듣"), new("듣는", false, "듣"), new("들으면", true, "들"), new("들어요", true, "들"),
            new DailyReviewFormRow("들었어요", true, "들"));
        Answer(session);
        var spot = session.Current!;
        spot.LookAlike.Should().Be("들다");
        spot.Options.Where(option => option.IsRight).Select(option => option.Text).Should().BeEquivalentTo(["들으면", "듣고", "듣는"]);
        spot.Options.Where(option => !option.IsRight).Select(option => option.Text).Should().BeEquivalentTo(["들면", "들고", "드는"]);
        while (!session.State.Finished)
            Answer(session);
        session.State.Outcomes.Should().ContainSingle().Which.NextVisitOn.Should().Be("2030-03-11", "a miss in the first session adds no visit");
    }

    [Fact]
    public void AMissedVisitComesBackTomorrowForWhatWasMissed_AndDoesNotUseUpTheVisit()
    {
        var word = Returning("weather", "날씨", "weather", visits: 1);
        var session = DailyReviewSession.Create(Material([word]));
        session.Begin();
        Answer(session).Word.Should().BeNull("the word has another step");
        var saved = Answer(session, right: false).Word!;

        (saved.VisitsDone, saved.NextVisitOn, saved.MissedStep).Should().Be((1, "2030-03-11", "Sentence"));
        word.Row!.MissedStep.Should().BeNull("the row that was read is not changed");
        session.State.Outcomes[0].Kind.Should().Be(DailyReviewOutcomeKind.ExtraVisit);

        var tomorrow = DailyReviewSession.Create(Material([word with { Row = saved }]) with { Day = Today.AddDays(1) });
        tomorrow.Begin();
        Kinds(tomorrow).First().Should().Be(DailyReviewStepKind.Sentence);
        tomorrow.State.Steps.Count(step => step.Stage == DailyReviewStage.Returning).Should().Be(1);
        var again = Answer(tomorrow).Word!;
        (again.VisitsDone, again.MissedStep, again.NextVisitOn).Should().Be((2, null, "2030-03-18"), "a week after the second visit");
    }

    [Theory]
    [InlineData(0, 1, "2030-03-13", false)]
    [InlineData(1, 2, "2030-03-17", false)]
    [InlineData(2, 3, null, true)]
    public void VisitsAreADay_ThreeDays_ThenAWeekApart_CountedFromTheDayTheyWereDone(int before, int after, string? next, bool done)
    {
        var word = Returning("weather", "날씨", "weather", visits: before);
        word.Row!.NextVisitOn = "2030-03-01"; // nine days late
        var session = DailyReviewSession.Create(Material([word]));
        session.Begin();
        Answer(session);
        var saved = Answer(session).Word!;

        saved.VisitsDone.Should().Be(after);
        (saved.CompletedAt is not null).Should().Be(done);
        if (next is not null)
            saved.NextVisitOn.Should().Be(next);
    }

    [Fact]
    public void ADontKnowIsAMiss_AndIWasCorrectTakesItBack()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")]));
        session.Begin();
        session.Type("날시요요", 500, Now);
        session.Answer.Verdict.Should().Be(DailyReviewVerdict.Wrong);
        session.CanOverride.Should().BeTrue();
        session.Override().Should().BeTrue();
        var right = session.Next(Now)!.Answer!;
        right.WasCorrect.Should().BeTrue();
        session.State.Missed.Should().BeEmpty();

        session.DontKnow(100, Now).Should().BeTrue();
        session.CanOverride.Should().BeFalse("there is no answer to defend");
        var advance = session.Next(Now)!;
        advance.Answer!.WasCorrect.Should().BeFalse();
        advance.Answer.UserInput.Should().BeNull();
        advance.Word!.MissedStep.Should().Be("Sentence");
    }

    [Fact]
    public void ASentenceNobodyGradedIsNeitherRightNorAMiss()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")]));
        session.Begin();
        Answer(session);
        session.Sentence("날씨가 좋아요.", null, null, null, 500, Now);
        var advance = session.Next(Now)!;

        advance.Answer!.WasCorrect.Should().BeNull();
        advance.Word!.VisitsDone.Should().Be(1);
    }

    [Fact]
    public void UpToTwoWordsCanBeAdded_AndAMixOfThemAllEndsTheSession()
    {
        var session = DailyReviewSession.Create(Material(candidates: [Listen, Promise, Borrow]));
        session.Swap("promise").Should().BeTrue();
        session.Begin();
        session.Add("listen").Should().BeFalse("not on the offer yet");
        while (session.Current!.Kind != DailyReviewStepKind.Offer)
            Answer(session);
        session.CanAdd.Select(word => word.WordId).Should().Equal("listen", "borrow");
        session.Add("borrow").Should().BeTrue();
        session.Current!.WordId.Should().Be("borrow");
        while (session.Current!.Kind != DailyReviewStepKind.Offer)
            Answer(session);
        session.Add("listen").Should().BeTrue();
        while (!session.State.Finished)
            Answer(session);

        session.State.Steps.Where(step => step.Stage == DailyReviewStage.Mix).Should().HaveCount(3);
        session.State.Outcomes.Should().HaveCount(3).And.OnlyContain(o => o.Kind == DailyReviewOutcomeKind.NewPick);
    }

    [Fact]
    public void MoreThanFiveReturning_LeavesNoPlannedPick_ButOneCanBeAdded()
    {
        var returning = Enumerable.Range(0, 6).Select(i => Returning("w" + i, "날씨" + i, "weather " + i)).ToArray();
        var session = DailyReviewSession.Create(Material(returning, [Listen]));
        session.State.PickWordId.Should().BeNull();
        session.Begin();
        while (session.Current!.Kind != DailyReviewStepKind.Offer)
            Answer(session);
        session.CanAdd.Should().ContainSingle();
    }

    [Fact]
    public void NothingReturningAndNothingMissedIsNoSession()
    {
        var material = Material();
        material.HasWork.Should().BeFalse();
        DailyReviewSession.Create(material).Begin().Should().BeFalse();
    }

    [Fact]
    public void ASavedSessionIsTakenUpWhereItWas_WithWhatWasTypedAndMarked()
    {
        var material = Material([Returning("weather", "날씨", "weather")], [Listen]);
        var session = DailyReviewSession.Create(material);
        session.Begin();
        session.Type("틀려요정말", 500, Now);
        var json = session.State.ToJson();

        var state = DailyReviewState.Read(json, "me", "2030-03-10")!;
        state.Should().BeEquivalentTo(session.State, options => options.WithStrictOrdering());
        var resumed = DailyReviewSession.Resume(material, state);
        resumed.CanGoOn.Should().BeFalse();
        resumed.Type("날씨", 100, Now).Should().BeTrue();
        resumed.Next(Now)!.Answer!.UserInput.Should().Be("틀려요정말", "the first answer is the one that counts");
        while (!resumed.State.Finished)
            Answer(resumed);

        DailyReviewState.Read(json, "someone else", "2030-03-10").Should().BeNull();
        DailyReviewState.Read(json, "me", "2030-03-11").Should().BeNull("tomorrow starts fresh");
        DailyReviewState.Read(json.Replace("\"version\":1", "\"version\":2"), "me", "2030-03-10").Should().BeNull();
        DailyReviewState.Read("{", "me", "2030-03-10").Should().BeNull();
    }

    [Fact]
    public void TheSameMaterialMakesTheSameSessionOnEveryDevice()
    {
        string Json()
        {
            var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")], [Listen, Promise]));
            session.Begin();
            return session.State.ToJson();
        }
        Json().Should().Be(Json());
    }

    [Fact]
    public void AQuickPassAsksOneQuestionForEachOfThreeWords_AndNeverChangesAVisit()
    {
        var session = DailyReviewSession.CreateQuickPass(Material(misses: [Listen, Promise, Borrow, new("cup", "컵", "cup", "noun")]));
        session.State.Steps.Should().HaveCount(3);
        while (!session.State.Finished)
        {
            var advance = Answer(session, right: false);
            advance.Word.Should().BeNull();
            advance.Answer!.Kind.Should().Be("quick");
            advance.Answer.DailyReviewWordId.Should().BeNull();
        }
        session.State.Outcomes.Should().BeEmpty();
    }

    [Fact]
    public void ReturningWordsAreNotNamedBeforeTheyAreRecalled()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")], [Listen]));
        session.State.ToJson().Should().NotContain("날씨");
        session.State.ReturningCount.Should().Be(1);
        session.Begin();
        session.Current!.Prompt.Should().Be("weather");
        session.Current.PromptIsTarget.Should().BeFalse("so nothing offers to play the answer");
    }

    [Fact]
    public void AMissedFormIsAskedAgainOnTheNextVisit()
    {
        var session = DailyReviewSession.Create(Material([Returning("listen", "듣다", "to listen", missedForm: true, kind: "verb")]));
        session.Begin();
        Kinds(session).Should().Equal(DailyReviewStepKind.Recall, DailyReviewStepKind.WhatChanged, DailyReviewStepKind.SpotForms,
            DailyReviewStepKind.TypeForm, DailyReviewStepKind.TypeForm, DailyReviewStepKind.TypeForm, DailyReviewStepKind.Sentence);
    }

    [Fact]
    public void AnswersHaveOneRowEach_HoweverOftenTheyAreSaved()
    {
        string[] Ids()
        {
            var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather")], [Listen]));
            session.Begin();
            var ids = new List<string>();
            while (!session.State.Finished)
                if (Answer(session).Answer is { } answer)
                    ids.Add(answer.Id);
            return [.. ids];
        }
        Ids().Should().OnlyHaveUniqueItems().And.Equal(Ids());
    }

    [Fact]
    public void AChoiceNeverHoldsASecondRightAnswer()
    {
        var session = DailyReviewSession.Create(Material(candidates: [Promise]));
        session.Begin();
        session.Current!.Options.Should().HaveCount(3);
        session.Current.Options.Select(option => option.Text).Should().NotContain("promise, vow", "it also says promise");
    }

    [Fact]
    public void ThePhraseToSayIsTheSavedExample_OrOneSetLater()
    {
        var session = DailyReviewSession.Create(Material(candidates: [Listen]));
        session.Begin();
        var say = session.State.Steps.Single(step => step.Kind == DailyReviewStepKind.Say);
        say.Answers.Should().Equal("들었어요");
        session.SetPhrase(say.Id, "음악을 들었어요", "I listened to music").Should().BeTrue();
        session.State.Steps.Single(step => step.Kind == DailyReviewStepKind.Say).Prompt.Should().Be("음악을 들었어요");

        var saved = DailyReviewSession.Create(Material(candidates: [Listen with { Example = "라디오를 들어요", ExampleMeaning = "I listen to the radio" }]));
        saved.Begin();
        saved.State.Steps.Single(step => step.Kind == DailyReviewStepKind.Say).Prompt.Should().Be("라디오를 들어요");
    }

    [Fact]
    public void TheProgressLineCountsTheWordsOfAStage()
    {
        var session = DailyReviewSession.Create(Material([Returning("weather", "날씨", "weather"), Returning("cup", "컵", "cup")], [Listen]));
        session.Begin();
        (session.Progress.Current, session.Progress.Word, session.Progress.Words).Should().Be((DailyReviewStage.Returning, 1, 2));
        Answer(session);
        session.Progress.Stages[0].Fraction.Should().Be(0.25);
        session.Progress.Stages.Select(stage => stage.Stage).Should().Equal(DailyReviewStage.Returning, DailyReviewStage.New, DailyReviewStage.Mix);
    }
}
