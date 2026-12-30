using System.Collections;
using System.Globalization;
using System.Resources;
using FluentAssertions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class DailyReviewRunnerTests
{
    private static readonly DateOnly Today = new(2030, 3, 10);
    private static readonly DateTime Now = new(2030, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private readonly Store _store = new();
    private readonly Help _help = new();

    private DailyReviewRunner Runner(DailyReviewMode mode = DailyReviewMode.Session) => new(_store, _help, new Clock(), "me", mode);

    [Fact]
    public async Task AFailedSaveIsKept_AndEveryAnswerIsSentInOrderWithTheNext()
    {
        var runner = Runner();
        (await runner.LoadAsync()).Should().BeTrue();
        (await runner.ApplyAsync(session => session.Begin())).Should().BeTrue();
        _store.Fails = true;
        for (var i = 0; i < 2; i++)
        {
            var step = runner.Session!.Current!;
            var right = step.Options.ToList().FindIndex(option => option.IsRight);
            (await runner.ApplyAsync(session => session.Choose(right, 500, Now))).Should().BeTrue();
            (await runner.NextAsync()).Should().BeTrue("the learner goes on while saving fails");
        }
        runner.HasUnsaved.Should().BeTrue();
        runner.SaveFailure.Should().NotBeNull();
        _store.Saved.Should().NotContain(save => save.Answer != null);

        _store.Fails = false;
        (await runner.RetryAsync()).Should().BeTrue();

        _store.Saved.Select(save => save.Answer?.Step).OfType<string>().Should().Equal("Meaning", "MeaningForm");
        runner.SaveFailure.Should().BeNull();
        _store.Saved[^1].State.Index.Should().Be(2);
    }

    [Fact]
    public async Task ASentenceNobodyCouldGradeCountsNeitherWay_AndALateGradeForAnotherStepIsDropped()
    {
        var runner = Runner();
        await runner.LoadAsync();
        var step = new DailyReviewStep { Id = "x", Kind = DailyReviewStepKind.Sentence, WordId = "listen", Word = "듣다", Meaning = "to listen" };
        _help.Throws = true;

        var grade = await runner.GradeAsync(step, "음악을 들었어요.", default);

        grade.UsedRight.Should().BeNull();
        runner.GradeFailure.Should().NotBeNull();
        _help.Asked.Should().Be(1, "asking again offline only makes the learner wait");
        await runner.ApplyAsync(session => session.Begin());
        (await runner.ApplyGradeAsync("x", "음악을 들었어요.", new(true, null, null), 10)).Should().BeFalse("that step is not on screen");
        runner.SendsBack(step, "음악을 들었어요.").Should().BeFalse();
        runner.SendsBack(step, "음악이 좋아요.").Should().BeTrue();
        runner.SendsBack(step, "음악이 좋아요.").Should().BeFalse("the second time the grader decides");
        runner.SendsBack(step with { Word = "gehen" }, "Ich ging nach Hause.").Should().BeFalse("only Korean forms are known here");
    }

    [Theory]
    [InlineData("음악을 들었어요\nI listened to music", "음악을 들었어요", "I listened to music")]
    [InlineData("\"음악을 들었어요.\"", "음악을 들었어요.", null)]
    [InlineData("음악을 듣었어요\nI listened", null, null)]
    [InlineData("흔들었어요\nI shook it", null, null)]
    [InlineData("음악을 들었어요 (eumak)\nI listened", null, null)]
    [InlineData("Sure! Here it is:\n음악을 들었어요\nI listened", null, null)]
    [InlineData(null, null, null)]
    public async Task AWrittenPhraseIsUsedOnlyWhenItHoldsTheFormTheRulesMade(string? answer, string? phrase, string? meaning)
    {
        var runner = Runner();
        await runner.LoadAsync();
        _help.Phrase = answer;

        var written = await runner.WritePhraseAsync(new() { Kind = DailyReviewStepKind.Say, Word = "듣다", Meaning = "to listen", Answers = ["들었어요"] }, default);

        (written?.Phrase, written?.Meaning).Should().Be((phrase, meaning));
    }

    [Fact]
    public void AGradeThatDidNotFindTheWordIsNoVerdict()
    {
        VocabQuizSentenceGrade grade = new("이 일에 익숙해졌어요.", false, "could not confirm", null, null, "", "", " ", "");
        DailyReviewSentenceGrade.From(grade, "익숙하다").Should().Be(DailyReviewSentenceGrade.Unavailable with { Unrecognized = true });
        DailyReviewSentenceGrade.From(grade with { HasVerifiedTargetUse = true }, "익숙하다").Should().Be(new DailyReviewSentenceGrade(false, "could not confirm", null));
        DailyReviewSentenceGrade.From(grade with { HasVerifiedTargetUse = true, GradeUnavailable = true }, "익숙하다").UsedRight.Should().BeNull();

        var german = DailyReviewSentenceGrade.From(grade, "gehen");
        var runner = Runner();
        runner.SendsBack(german, "Das Wetter ist gut.").Should().BeTrue("the word may only have been forgotten");
        runner.SendsBack(german, "Das Wetter ist gut. ").Should().BeFalse("the same sentence again counts");
        german.UsedRight.Should().BeFalse();
    }

    [Theory]
    [InlineData(1, true, 2)]
    [InlineData(2, null, 2)]
    public async Task AnAnswerThatCouldNotBeReadIsAskedForOnceMore(int failures, bool? right, int asked)
    {
        var runner = Runner();
        await runner.LoadAsync();
        _help.ServerErrors = failures;

        var grade = await runner.GradeAsync(new() { Kind = DailyReviewStepKind.Sentence, Word = "잊다" }, "잊지 마세요", default);

        (grade.UsedRight, _help.Asked).Should().Be((right, asked));
    }

    [Fact]
    public void ASentenceThatSaysSomethingWrongIsCorrected_AndStillCountsForTheWord()
    {
        VocabQuizSentenceGrade Grade(double accuracy, string sentence, string better) =>
            new(sentence, true, "Natural.", accuracy, 60, "", "", better, "") { HasVerifiedTargetUse = true };
        var resources = new ResourceManager("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
        var text = new DailyReviewText(key => resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);
        var step = new DailyReviewStep { Kind = DailyReviewStepKind.Sentence, Word = "여행" };

        var wrongTime = DailyReviewSentenceGrade.From(Grade(75, "지난 주에 여행 갈 거예요", "다음 주에 여행 갈 거예요."), "여행");
        wrongTime.UsedRight.Should().BeTrue();
        text.Feedback(step, new() { Verdict = DailyReviewVerdict.Right, Feedback = wrongTime.Feedback, Model = wrongTime.Model })
            .Should().Be(new DailyReviewFeedback("You used 여행 well", "Natural.", true, "The sentence should be: 다음 주에 여행 갈 거예요."));
        DailyReviewSentenceGrade.From(Grade(75, "지난 주에 여행 갈 거예요", "지난주에 여행 갔어요. / 다음 주에 여행 갈 거예요."), "여행").Model
            .Should().Be("다음 주에 여행 갈 거예요.", "of two offered, the nearest to what was written");
        DailyReviewSentenceGrade.From(Grade(100, "여행이 재미있어요", "여행은 재미있어요."), "여행").Model.Should().BeNull("style alone is not corrected");
        DailyReviewSentenceGrade.From(Grade(90, "여행이 재미있어요", "여행이 재미있어요."), "여행").Model.Should().BeNull("it is the same sentence");

        var corrected = Grade(100, "여행을 재미있어요", "여행은 참 즐거웠어요.") with { CorrectedSentence = "여행이 재미있어요" };
        DailyReviewSentenceGrade.From(corrected, "여행").Model.Should().Be("여행이 재미있어요", "the learner's own sentence, put right, comes before another one");
        DailyReviewSentenceGrade.From(corrected with { Accuracy = 90, CorrectedSentence = "여행을 재미있어요." }, "여행").Model.Should().BeNull("the grader changed nothing");
        DailyReviewSentenceGrade.From(corrected with { UsageCorrect = false, TargetUsedForm = "여행을" }, "여행").Model.Should().Be("여행이 재미있어요", "the word itself was put right");
        DailyReviewSentenceGrade.From(corrected with { UsageCorrect = false, TargetUsedForm = "여행" }, "여행").Model.Should().Be("여행은 참 즐거웠어요.", "the misuse is still in it");
        DailyReviewSentenceGrade.From(corrected with { UsageCorrect = false, CorrectedSentence = null }, "여행").Model.Should().Be("여행은 참 즐거웠어요.");

        text.Feedback(step with { Word = "부르다" }, new() { Verdict = DailyReviewVerdict.NotJudged, Unrecognized = true })!.Title
            .Should().Be("부르다 wasn't recognized in your sentence");
        text.Feedback(step, new() { Verdict = DailyReviewVerdict.NotJudged })!.Title.Should().Be("Not graded this time");
    }

    [Fact]
    public async Task LeavingAPageNothingHappenedInWritesNothing_AndEachSaveHasItsOwnTime()
    {
        var clock = new MovingClock();
        var runner = new DailyReviewRunner(_store, _help, new Clock(), "me", clock: clock);
        await runner.LoadAsync();
        await runner.ApplyAsync(session => session.Begin());
        var saved = _store.Saved.Count;
        await runner.KeepAsync();
        _store.Saved.Should().HaveCount(saved);
        runner.Session!.SetDraft("무언가");
        clock.Now = clock.Now.AddMinutes(20);
        await runner.KeepAsync();
        _store.Saved.Should().HaveCount(saved + 1);
        (_store.Times[^1] - _store.Times[0]).Should().Be(TimeSpan.FromMinutes(20));
    }

    [Fact]
    public async Task ALetterTypedWhileAPhraseArrivesIsNotLost()
    {
        var runner = Runner();
        await runner.LoadAsync();
        await runner.ApplyAsync(session => session.Begin());
        var say = runner.Session!.State.Steps.First(step => step.Kind == DailyReviewStepKind.Say).Id;
        for (var i = 0; i < 300; i++)
        {
            var (text, phrase) = ("글" + i, "말" + i);
            await Task.WhenAll(Task.Run(() => runner.Session.SetDraft(text)), Task.Run(() => runner.ApplyAsync(session => session.SetPhrase(say, phrase, null))));
            runner.Session.Answer.Draft.Should().Be(text);
            runner.Session.State.Steps.First(step => step.Id == say).Prompt.Should().Be(phrase);
        }
    }

    [Fact]
    public void AStoredSessionThatIsFurtherAlongIsKept()
    {
        DailyReviewState At(int index, bool finished = false) => new() { UserId = "me", Day = "2030-03-10", Index = index, Finished = finished,
            Steps = [new(), new(), new()] };
        DailyReviewSessionRows.IsFurther(At(2).ToJson(), At(1)).Should().BeTrue();
        DailyReviewSessionRows.IsFurther(At(3, finished: true).ToJson(), At(2)).Should().BeTrue();
        DailyReviewSessionRows.IsFurther(At(2).ToJson(), At(2)).Should().BeFalse("the same step, with a new draft");
        DailyReviewSessionRows.IsFurther(At(2).ToJson(), At(3, finished: true)).Should().BeFalse();
        DailyReviewSessionRows.IsFurther(null, At(0)).Should().BeFalse();
    }

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2030, 3, 10, 15, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task ConjugationRecognizesThenMakesForms_NamesNoReturningWord_AndSavesNothing()
    {
        var runner = Runner(DailyReviewMode.Conjugation);
        await runner.LoadAsync();
        var first = Finish(runner);
        first.Select(step => step.WordId).Distinct().Should().HaveCount(3).And.NotContain("back").And.NotContain("cup");
        first.Should().OnlyContain(step => step.Stage == DailyReviewStage.Forms
            && (step.Kind == DailyReviewStepKind.WhatChanged || step.Kind == DailyReviewStepKind.SpotForms || step.Kind == DailyReviewStepKind.TypeForm));
        foreach (var word in first.GroupBy(step => step.WordId))
            word.Select(step => (int)step.Kind).Should().BeInAscendingOrder("forms are recognized before they are made");
        runner.Session!.State.Outcomes.Should().BeEmpty();

        runner.NextRound().Should().BeTrue();
        Finish(runner).Select(step => step.WordId).Distinct().Should().NotEqual(first.Select(step => step.WordId).Distinct());
        _store.Saved.Should().BeEmpty();

        List<DailyReviewStep> Finish(DailyReviewRunner on)
        {
            while (on.Session!.Current is { } step)
            {
                if (step.Kind == DailyReviewStepKind.SpotForms)
                {
                    for (var i = 0; i < step.Options.Length; i++)
                        if (step.Options[i].IsRight)
                            on.Session.Toggle(i);
                    on.Session.CheckForms(1, Now).Should().BeTrue();
                }
                else if (step.Kind == DailyReviewStepKind.TypeForm)
                    on.Session.Type(step.Answers[0], 1, Now).Should().BeTrue();
                on.NextAsync().Result.Should().BeTrue();
            }
            return [.. on.Session.State.Steps];
        }
    }

    [Fact]
    public async Task NotTodayEndsTheQuickPassForTheDay()
    {
        var runner = Runner(DailyReviewMode.QuickPass);
        await runner.LoadAsync();

        (await runner.DeclineQuickPassAsync()).Should().BeTrue();

        var state = _store.Saved.Should().ContainSingle().Which.State;
        (state.IsQuickPass, state.Finished).Should().Be((true, true));
        (_store.Day with { PlanFinished = true, QuickPass = state }).OffersQuickPass.Should().BeFalse();
        (_store.Day with { PlanFinished = true }).OffersQuickPass.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("ko")]
    public void EveryTextTheRulesCanAskForExists(string culture)
    {
        var keys = new ResourceManager("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly)
            .GetResourceSet(CultureInfo.GetCultureInfo(culture), true, false)!.Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => entry.Value as string);
        var asked = new List<string>();
        var text = new DailyReviewText(key => { asked.Add(key); return keys.GetValueOrDefault(key) ?? string.Empty; });
        foreach (var kind in Enum.GetValues<DailyReviewStepKind>())
        {
            var step = new DailyReviewStep { Kind = kind, Word = "듣다", Meaning = "to listen", Prompt = "들었어요", Answers = ["듣다"], Ending = "(으)면", LookAlike = "들다" };
            _ = text.Instruction(step, "Korean") + text.Hint(step) + text.Hint(step with { LookAlike = null }) + text.Hint(step with { LookAlikeMeaning = "to lift" }) + text.Hint(step with { PickedOn = "2030-03-09" });
            foreach (var verdict in Enum.GetValues<DailyReviewVerdict>())
                foreach (var overridden in new[] { true, false })
                    text.Feedback(step, new() { Verdict = verdict, Overridden = overridden, MustRetype = overridden });
        }
        _ = text.Instruction(new() { Kind = DailyReviewStepKind.Offer }, "Korean");
        foreach (var form in Enum.GetValues<KoreanForm>())
            text.Hint(new() { Kind = DailyReviewStepKind.TypeForm, Form = form });
        foreach (var stem in Enum.GetValues<KoreanStemClass>().Where(stem => stem != KoreanStemClass.Regular))
            text.WhatChanged(new() { Word = "듣다", StemClass = stem });
        foreach (var stage in Enum.GetValues<DailyReviewStage>())
            text.Stage(stage);
        foreach (var finished in new[] { true, false })
            foreach (var pick in new[] { true, false })
                for (var words = 0; words < 3; words++)
                {
                    var day = Day(words, pick) with { PlanFinished = finished };
                    _ = text.Tile(day) + text.Guided(day) + text.Tile(day with { Session = new() { Started = true } });
                }
        asked.Distinct().Where(key => !keys.ContainsKey(key)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("고르다", KoreanStemClass.Reu, KoreanForm.PolitePresent, "골라요", "고라요", "One syllable is different: 골, not 고.", true)]
    [InlineData("고르다", KoreanStemClass.Reu, KoreanForm.PolitePresent, "골라요", "골라", "One syllable is missing: 요.", false)]
    [InlineData("고르다", KoreanStemClass.Reu, KoreanForm.If, "고르면", "고르으면", "There is one syllable too many: 으.", false)]
    [InlineData("만들다", KoreanStemClass.RieulDrops, KoreanForm.If, "만들면", "만들으면", "There is one syllable too many: 으.", true)]
    [InlineData("만들다", KoreanStemClass.RieulDrops, KoreanForm.PolitePresent, "만들어요", "만드러요", null, false)]
    [InlineData("춥다", KoreanStemClass.Bieup, KoreanForm.PolitePresent, "추워요", "추어요", "One syllable is different: 워, not 어.", true)]
    [InlineData("받다", KoreanStemClass.Regular, KoreanForm.PolitePresent, "받아요", "발아요", "One syllable is different: 받, not 발.", false)]
    [InlineData("고르다", KoreanStemClass.Reu, KoreanForm.PolitePresent, "골라요", "", null, true)]
    public void AMissedFormSaysWhatDiffersAndTheRuleOnlyWhenItIsTheReason(string word, KoreanStemClass stem, KoreanForm form,
        string right, string typed, string? difference, bool reason)
    {
        var resources = new ResourceManager("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
        var text = new DailyReviewText(key => resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);
        var step = new DailyReviewStep { Kind = DailyReviewStepKind.TypeForm, Word = word, StemClass = stem, Form = form, Answers = [right] };
        var compared = DailyReviewText.Compare(step, new() { Verdict = DailyReviewVerdict.Wrong, Input = typed });

        (compared is null).Should().Be(typed.Length == 0);
        text.Difference(compared).Should().Be(difference);
        (text.Reason(step, compared) is not null).Should().Be(reason);
    }

    [Theory]
    [InlineData("고라요", "골라요")]
    [InlineData("고루다", "고르다")]
    [InlineData("잊다", "고르다")]
    public void ANearMissOnAnotherRightAnswerIsComparedWithThatOne(string typed, string shown) =>
        DailyReviewText.Nearest(new() { Kind = DailyReviewStepKind.Recall, Answers = ["고르다", "골라요", "골랐어요"] }, typed).Should().Be(shown);

    [Fact]
    public void AStemChangedWhereItStaysIsSaidSo()
    {
        var resources = new ResourceManager("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
        var text = new DailyReviewText(key => resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);
        var step = new DailyReviewStep { Kind = DailyReviewStepKind.TypeForm, Word = "부르다", StemClass = KoreanStemClass.Reu, Form = KoreanForm.If, Ending = "(으)면", Answers = ["부르면"] };
        text.Reason(step, AnswerComparison.Of("불러면", "부르면")).Should().Be("부르 stays as it is before (으)면.");
        text.Reason(step, AnswerComparison.Of("부르으면", "부르면")).Should().BeNull("the stem was kept");
    }

    [Fact]
    public void TheOneNewWordHasNoCount()
    {
        var text = new DailyReviewText(key => key == "DailyReview_StageOf" ? "{0}, {1} of {2}" : key);
        text.Progress(new([], DailyReviewStage.New, 1, 1)).Should().Be("DailyReview_StageNew");
        text.Progress(new([], DailyReviewStage.New, 2, 2)).Should().Be("DailyReview_StageNew, 2 of 2");
        text.Progress(new([], DailyReviewStage.Returning, 1, 1)).Should().Be("DailyReview_StageReturning, 1 of 1");
    }

    [Fact]
    public void TheStudyPageSaysHowMany_AndNeverWhich()
    {
        using var _ = new CultureScope("en");
        var resources = new ResourceManager("SentenceStudio.Resources.Strings.AppResources", typeof(DailyReviewText).Assembly);
        var text = new DailyReviewText(key => resources.GetString(key, CultureInfo.GetCultureInfo("en"))!);
        text.Instruction(new() { Kind = DailyReviewStepKind.Meaning, Prompt = "고르다" }, "Korean").Should().Be("What does this mean?");
        text.Instruction(new() { Kind = DailyReviewStepKind.MeaningForm, Prompt = "골랐어요" }, "Korean").Should().Be("Which word is this a form of?");
        text.Hint(new() { Kind = DailyReviewStepKind.Recall, PickedOn = "2030-03-09" }).Should().Be("You worked on it on Saturday, March 9.");
        text.Hint(new() { Kind = DailyReviewStepKind.Recall }).Should().BeNull();
        text.Guided(Day(3, true)).Should().Be("3 words returning, 1 to work on");
        text.Guided(Day(1, false)).Should().Be("1 word returning");
        text.Guided(Day(0, true)).Should().Be("1 word to work on");
        text.Guided(Day(0, false)).Should().BeNull();
        text.Tile(Day(3, true)).Should().Be("3 returning");
        text.Tile(Day(0, true)).Should().BeNull();
        text.Tile(Day(3, true) with { Session = new() { Started = true } }).Should().Be("Resume");
        var begun = new DailyReviewState { Started = true, PickWordId = "listen", Outcomes = [new("back", "쓰다", "to write", DailyReviewOutcomeKind.NextVisit, null)] };
        text.Guided(Day(2, true) with { Session = begun }).Should().Be("1 word returning, 1 to work on", "one is done already");
        text.Guided(Day(3, true) with { PlanFinished = true }).Should().Be("1 word saved for tomorrow");
        text.Tile(Day(0, true) with { PlanFinished = true }).Should().Be("1 for tomorrow");
    }

    private static DailyReviewDay Day(int returning, bool pick)
    {
        DailyReviewWordInfo listen = new("listen", "듣다", "to listen", "verb", Misses: 2);
        return new(new("me", "Korean", "English", Today, Today.AddDays(-1),
            [.. Enumerable.Range(0, returning).Select(i => new DailyReviewWordInfo(i == 0 ? "back" : "back" + i, "쓰다", "to write", "verb")
                { Row = new() { Id = "r" + i, VocabularyWordId = "back" } })],
            pick ? [listen] : [],
            [
                listen, new("back", "쓰다", "to write", "verb"), new("read", "읽다", "to read", "verb"), new("win", "이기다", "to win", "verb"),
                new("speak", "말하다", "to speak", "verb"), new("eat", "먹다", "to eat", "verb"), new("make", "만들다", "to make", "verb"),
                new("cup", "컵", "cup", "noun"), new("borrow", "빌리다", "to borrow", "verb"),
            ], [listen]), null, null, false, [], new HashSet<string>());
    }

    private sealed class Store : IDailyReviewStore
    {
        public DailyReviewDay Day { get; } = DailyReviewRunnerTests.Day(1, true) with { };
        public bool Fails { get; set; }
        public List<DailyReviewSave> Saved { get; } = [];
        public List<DateTime> Times { get; } = [];

        public Task<DailyReviewDay?> ReadDayAsync(string owner, IPlanDateContext date, CancellationToken cancellationToken = default) =>
            Task.FromResult<DailyReviewDay?>(Day with { Material = Day.Material with { Returning = [] } });

        public Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            if (Fails)
                throw new Microsoft.Data.Sqlite.SqliteException("busy", 5);
            Saved.Add(save);
            Times.Add(nowUtc);
            return Task.FromResult(true);
        }
    }

    private sealed class Help : IDailyReviewLanguageHelp
    {
        public bool Throws { get; set; }
        public string? Phrase { get; set; }
        public int ServerErrors { get; set; }
        public int Asked { get; private set; }

        public Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word, string targetLanguage,
            string nativeLanguage, CancellationToken cancellationToken)
        {
            Asked++;
            if (ServerErrors-- > 0)
                throw new HttpRequestException("unreadable", null, System.Net.HttpStatusCode.InternalServerError);
            return Throws ? throw new HttpRequestException("offline") : Task.FromResult(new DailyReviewSentenceGrade(true, null, null));
        }

        public string? Note { get; set; }
        public Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult(Note);

        public Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult(Phrase);
    }

    private sealed class Clock : IPlanDateContext
    {
        public DateTime UtcNow => Now;
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
        public DateOnly UserLocalDate => Today;
        public DateOnly ToUserLocal(DateTime utc) => DateOnly.FromDateTime(utc);
        public DateTime ToUtcMidnight(DateOnly userLocal) => userLocal.ToDateTime(default, DateTimeKind.Utc);
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _before = CultureInfo.CurrentCulture;
        public CultureScope(string name) => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        public void Dispose() => CultureInfo.CurrentCulture = _before;
    }
}
