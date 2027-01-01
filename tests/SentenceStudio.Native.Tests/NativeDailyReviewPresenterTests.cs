using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>The presenter around the shared session: leaving, audio, recording, grading off the gate.</summary>
public sealed class NativeDailyReviewPresenterTests
{
    private static readonly string A = NativeSliceFixture.UserA;
    private readonly Store _store = new();
    private readonly Help _help = new();
    private readonly ScratchShadowingSpeech _speech = new();
    private readonly ScratchShadowingPlayer _player = new();
    private readonly Microphone _microphone = new();

    private async Task<(NativeSliceFixture Fixture, NativeDailyReviewPresenter Presenter)> OpenAsync(
        string route = NativeActivityCatalog.DailyReview, bool quick = false)
    {
        var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        Assert.Equal(NativePhase.Ready, (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var presenter = ActivatorUtilities.CreateInstance<NativeDailyReviewPresenter>(fixture.Provider,
            _store, _help, _speech, _player, _microphone, new PlanDateContext(TimeZoneInfo.Utc, () => new DateTime(2030, 3, 10, 15, 0, 0, DateTimeKind.Utc)));
        presenter.Text = new(key => key);
        await presenter.OpenAsync(new(route, A, new(2026, 9, 28), null, [], null, [], false, null,
            NativeActivityCatalog.ForRoute(route)!.TimerType, QuickPass: quick));
        return (fixture, presenter);
    }

    private static async Task<NativeDailyReviewState> ToAsync(NativeDailyReviewPresenter presenter, DailyReviewStepKind kind)
    {
        while (presenter.State.Step is { } step && step.Kind != kind)
        {
            if (!step.Options.IsEmpty)
                await presenter.ChooseAsync(step.Options.ToList().FindIndex(option => option.IsRight));
            else if (step.Kind == DailyReviewStepKind.Sentence || step.Kind == DailyReviewStepKind.Recall)
            {
                presenter.SetDraft(step.Kind == DailyReviewStepKind.Recall ? step.Answers[0] : "음악을 들었어요.");
                await presenter.CheckAsync();
            }
            Assert.True(presenter.State.CanGoOn);
            await presenter.NextAsync();
        }
        return presenter.State;
    }

    [Fact]
    public async Task ASessionRunsToItsEnd_AndWhatIsShownIsWhatIsHeard()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            Assert.False(presenter.State.Review!.Started);
            Assert.Equal((2, 7), (presenter.State.PickMisses, presenter.State.Minutes));
            _help.Phrase = "음악을 들었어요\nI listened to music";
            await presenter.BeginAsync();

            await ToAsync(presenter, DailyReviewStepKind.Recall);
            Assert.Null(presenter.State.Audible);
            var say = await ToAsync(presenter, DailyReviewStepKind.Say);
            await WaitAsync(presenter, state => !state.PhraseLoading);
            say = presenter.State;
            Assert.Equal(("음악을 들었어요", "I listened to music"), (say.Step!.Prompt, say.Step.PromptMeaning));
            var playing = await presenter.HearAsync();
            Assert.Equal((A, "음악을 들었어요", "Korean"), Assert.Single(_speech.Requests));
            Assert.Equal(NativeDailyReviewSound.Example, playing.Sound);

            await ToAsync(presenter, (DailyReviewStepKind)(-1));
            Assert.True(presenter.State.Review!.Finished);
            Assert.True(_store.Saved[^1].State.Finished);
            Assert.Contains(_store.Saved, save => save.Word is { VisitsDone: 0 });
            Assert.Equal(NativeDestination.TodaysPlan, (await presenter.ExitAsync()).Destination);
        }
    }

    [Theory]
    [InlineData("You typed 듣다 from its meaning with no help. That is the harder direction, so it counts.", false, true)]
    [InlineData("You have mastered 듣다 now, so there is nothing more to do.", false, false)]
    [InlineData("You typed 듣다 from its meaning with no help. Say it once more.", true, false)]
    public async Task TheFinishIsThereAtOnce_AndItsNoteWhenOneCanBeUsed(string written, bool hangs, bool used)
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            presenter.NoteLimit = TimeSpan.FromMilliseconds(hangs ? 50 : 10_000);
            (_help.Note, _help.HangNote) = (written, hangs);
            Assert.NotNull(presenter.State.Start);
            await presenter.BeginAsync();
            Assert.Null(presenter.State.Start);
            await ToAsync(presenter, (DailyReviewStepKind)(-1));
            await WaitAsync(presenter, state => state.Note is not null);

            var finish = presenter.State.Finish!;
            Assert.Equal("듣다", finish.Words.Single().Word);
            Assert.Equal(used ? written : finish.Feedback, presenter.State.Note);
            await WaitAsync(presenter, _ => _store.Saved[^1].State.Note == (used ? written : null));
        }
    }

    [Fact]
    public async Task ASessionBegunBeforeIsTakenUpFromAScreenOfItsOwn()
    {
        var (first, before) = await OpenAsync();
        using (first)
        using (before)
        {
            await before.BeginAsync();
            await ToAsync(before, DailyReviewStepKind.Recall);
        }
        _store.Session = _store.Saved[^1].State;
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            Assert.True(presenter.State.IsResuming);
            Assert.NotNull(presenter.State.Start);
            var going = await presenter.ContinueAsync();
            Assert.Null(going.Start);
            Assert.Equal(DailyReviewStepKind.Recall, going.Step!.Kind);
        }
    }

    [Fact]
    public async Task BackWorksAtOnceWhileASentenceIsGraded_AndKeepsWhatWasTyped()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            await ToAsync(presenter, DailyReviewStepKind.Sentence);
            _help.Hang = new();
            presenter.SetDraft("음악이 좋아요.");
            Assert.True((await presenter.CheckAsync()).NotInThere);
            Assert.Empty(_help.Graded);
            presenter.SetDraft("매일 음악을 들어요.");
            var grading = presenter.CheckAsync();
            // The check waits its turn behind a phrase that may still be arriving.
            await WaitAsync(presenter, state => state.IsGrading);
            Assert.False(presenter.State.CanGoOn);

            var left = await presenter.ExitAsync().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(NativeDestination.TodaysPlan, left.Destination);
            Assert.Equal(NativeDestination.TodaysPlan, (await grading.WaitAsync(TimeSpan.FromSeconds(5))).Destination);
            Assert.Equal("매일 음악을 들어요.", _store.Saved[^1].State.Answer.Draft);
            Assert.Equal(DailyReviewVerdict.None, _store.Saved[^1].State.Answer.Verdict);
        }
    }

    [Fact]
    public async Task AGraderThatNeverAnswersLetsTheLearnerGoOn()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            await ToAsync(presenter, DailyReviewStepKind.Sentence);
            presenter.HelpLimit = TimeSpan.FromMilliseconds(50);
            _help.Hang = new();
            presenter.SetDraft("매일 음악을 들어요.");

            var state = await presenter.CheckAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(DailyReviewVerdict.NotJudged, state.Answer.Verdict);
            Assert.True(state.CanGoOn);
        }
    }

    [Fact]
    public async Task ARecordingIsPlayedBack_KeptInMemory_AndGoneWithTheStep()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            await ToAsync(presenter, DailyReviewStepKind.Say);
            await WaitAsync(presenter, state => !state.PhraseLoading);
            Assert.True((await presenter.RecordAsync()).IsRecording);
            _microphone.Capture!(new byte[4800]);
            var stopped = await presenter.RecordAsync();
            Assert.Equal((false, true), (stopped.IsRecording, stopped.HasRecording));
            Assert.Equal(NativeDailyReviewSound.Mine, (await presenter.PlayMineAsync()).Sound);
            _player.RaiseEnded();
            await WaitAsync(presenter, state => state.Sound == NativeDailyReviewSound.None);

            // One after the other: the end of the example starts the learner's own.
            Assert.Equal(NativeDailyReviewSound.Example, (await presenter.PlayBothAsync()).Sound);
            _player.RaiseEnded();
            await WaitAsync(presenter, state => state.Sound == NativeDailyReviewSound.Mine);
            Assert.Equal(NativeDailyReviewSound.None, (await presenter.PlayBothAsync()).Sound);
            _speech.Status = NativeSpeechClipStatus.Offline;
            Assert.Equal(NativeDailyReviewSound.Mine, (await presenter.PlayBothAsync()).Sound);
            _speech.Status = NativeSpeechClipStatus.Ready;

            Assert.False((await presenter.NextAsync()).HasRecording);
            Assert.DoesNotContain(_store.Saved, save => save.Answer?.Step == "Say");
        }
    }

    [Fact]
    public async Task WithoutAMicrophoneTheLearnerIsToldAndGoesOn()
    {
        _microphone.Allowed = false;
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            await ToAsync(presenter, DailyReviewStepKind.Say);
            var state = await presenter.RecordAsync();
            Assert.Equal("DailyReview_MicDenied", state.Notice?.Key);
            Assert.False(state.IsRecording);
            Assert.True(state.CanGoOn);
        }
    }

    [Fact]
    public async Task ADayThatCannotBeReadCanBeTriedAgain_AndNothingToReviewSaysSo()
    {
        _store.ReadFails = true;
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            Assert.Equal((NativePhase.Error, "DailyReview_LoadFailed"), (presenter.State.Phase, presenter.State.ErrorKey));
            _store.ReadFails = false;
            _store.Empty = true;
            Assert.Equal(NativePhase.Empty, (await presenter.RetryAsync()).Phase);
        }
    }

    [Fact]
    public async Task ConjugationAndTheQuickPassOpenFromTheirOwnLaunches()
    {
        var (fixture, presenter) = await OpenAsync(NativeActivityCatalog.Conjugation);
        using (fixture)
        using (presenter)
        {
            Assert.Equal(DailyReviewStage.Forms, presenter.State.Step!.Stage);
            Assert.Empty(_store.Saved);
        }
        (fixture, presenter) = await OpenAsync(quick: true);
        using (fixture)
        using (presenter)
        {
            Assert.Equal(DailyReviewStage.QuickPass, presenter.State.Step!.Stage);
            Assert.True(fixture.Provider.GetRequiredService<NativeActivityLaunchService>().QuickPass() is
                { QuickPass: true, IsPlanItem: false, ActivityType: PlanActivityType.DailyReview });
        }
    }

    [Fact]
    public async Task SamIsToldWhatIsAsked_AndThatTheAnswerIsHiddenUntilItIsGiven()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            await ToAsync(presenter, DailyReviewStepKind.Recall);
            var asked = NativeSamScreen.DailyReview(presenter.State);
            Assert.True(asked.AnswerHidden);
            Assert.Equal("to listen", Assert.Single(asked.Items).Label);
            Assert.DoesNotContain(asked.Items, item => (item.Label + item.Detail).Contains("듣다"));

            await presenter.DontKnowAsync();
            Assert.False(NativeSamScreen.DailyReview(presenter.State).AnswerHidden);
        }
    }

    [Fact]
    public async Task AStudyTimeThatIsTooShortCanBeMadeLonger_ForTheLanguageStudiedOnly()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            fixture.SetPlanActivities(A, (nameof(PlanActivityType.Reading), fixture.ResourceId(A), null, 8, 1),
                (nameof(PlanActivityType.Writing), fixture.ResourceId(A), null, 10, PlanStepTypes.FirstExtraPriority));
            var dashboard = fixture.Dashboard;
            var plan = await dashboard.GenerateAsync();
            Assert.Equal((1, 8), (plan.TotalCount, plan.EstimatedTotalMinutes));
            Assert.True(plan.Cards.Single(card => card.Activity == PlanActivityType.Writing).IsExtra);
            var upgrade = NativeStudyBoard.Upgrade(plan);
            Assert.NotNull(upgrade);
            Assert.True(upgrade.LongerMinutes > upgrade.Minutes);

            Assert.Same(plan, await dashboard.StudyLongerAsync(upgrade.LongerMinutes + 1));
            var longer = await dashboard.StudyLongerAsync(upgrade.LongerMinutes);

            Assert.Equal(upgrade.LongerMinutes, longer.SessionMinutes);
        }
    }

    [Fact]
    public async Task ALongerStudyTimeIsOfferedOncePerDay_AndItCanBeTakenAfterTheStepIsDone()
    {
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            fixture.SetPlanActivities(A, (nameof(PlanActivityType.Reading), fixture.ResourceId(A), null, 8, 1),
                (nameof(PlanActivityType.Writing), fixture.ResourceId(A), null, 10, PlanStepTypes.FirstExtraPriority));
            var dashboard = fixture.Dashboard;
            var plan = await dashboard.GenerateAsync();
            Assert.Null(NativeStudyBoard.Upgrade(plan, plan.Cards.Single(card => card.Activity == PlanActivityType.Reading)));
            Assert.Null(dashboard.OfferStudyTime(null));
            var opened = NativeStudyBoard.Upgrade(plan, plan.Cards.Single(card => card.Activity == PlanActivityType.Writing) with { IsCompleted = true });
            Assert.NotNull(opened);

            Assert.Equal(opened, dashboard.OfferStudyTime(opened));
            Assert.Null(dashboard.OfferStudyTime(opened));
            // Accepted over a round's summary: saved at once, and planned on the way back to Study.
            Assert.False(await dashboard.SaveStudyTimeAsync(opened.LongerMinutes + 1));
            Assert.True(await dashboard.SaveStudyTimeAsync(opened.LongerMinutes));
            Assert.Equal(opened.LongerMinutes, (await dashboard.RefreshAsync()).SessionMinutes);
            Assert.Equal(opened.LongerMinutes, (await dashboard.StudyLongerAsync(opened.LongerMinutes)).SessionMinutes);
        }
    }

    [Fact]
    public async Task TheStudyScreenReadsTheDayItIsNow_NotTheDayTheAppWasOpened()
    {
        var now = new DateTime(2030, 3, 10, 23, 0, 0, DateTimeKind.Utc);
        var review = new NativeStudyReview(_store, () => new PlanDateContext(TimeZoneInfo.Utc, () => now), null!);
        await review.ReadAsync(A, default);
        now = now.AddHours(2);
        await review.ReadAsync(A, default);
        Assert.Equal([new DateOnly(2030, 3, 10), new DateOnly(2030, 3, 11)], _store.Days);
    }

    [Fact]
    public void ARecordingIsAWavFileOfTheSamplesTaken()
    {
        var wav = NativeDailyReviewPresenter.Wav([1, 2, 3, 4]);
        Assert.Equal(48, wav.Length);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(24000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(4, BitConverter.ToInt32(wav, 40));
        Assert.Equal([1, 2, 3, 4], wav[44..]);
    }

    [Fact]
    public async Task YouAgainShowsItsPlacesFirst_ItsTranslationOnlyWhenAsked_ThenAsksForASentence()
    {
        _store.Again = new("familiar", "익숙하다", "to be familiar", [new("book", "Textbook", "class", "이 노래가 익숙해요."), new("ghost", "Ghost", null, "익숙한 목소리인데?")], 2);
        var (fixture, presenter) = await OpenAsync();
        using (fixture)
        using (presenter)
        {
            await presenter.BeginAsync();
            while (presenter.State.Step is { IsAgain: false } step)
            {
                await ToAsync(presenter, step.Kind);
                if (!step.Options.IsEmpty)
                    await presenter.ChooseAsync(step.Options.ToList().FindIndex(option => option.IsRight));
                else if (step.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.Sentence)
                {
                    presenter.SetDraft(step.Kind == DailyReviewStepKind.Recall ? step.Answers[0] : "음악을 들었어요.");
                    await presenter.CheckAsync();
                }
                await presenter.NextAsync();
            }
            Assert.True(presenter.State.ShowsPlaces);
            Assert.False(presenter.State.Types);
            Assert.Equal("익숙하다", presenter.State.Audible);

            await presenter.TranslatePlaceAsync(0);
            Assert.Equal("DailyReview_TranslateFailed", presenter.State.Notice?.Key);
            Assert.Null(presenter.State.TranslatingPlace);
            _help.Translation = "This song is familiar.";
            await presenter.TranslatePlaceAsync(0);
            Assert.Null(presenter.State.Notice);
            Assert.Equal(["This song is familiar.", null], presenter.State.Step!.Places.Select(place => place.Meaning));

            await presenter.UseInSentenceAsync();
            Assert.True(presenter.State.Types);
            presenter.SetDraft("저는 이 일이 익숙해요.");
            await presenter.CheckAsync();
            Assert.Equal("저는 이 일이 익숙해요.", _help.Graded[^1]);
            await presenter.NextAsync();
            Assert.True(presenter.State.Review!.Finished);
        }
    }

    private static async Task WaitAsync(NativeDailyReviewPresenter presenter, Func<NativeDailyReviewState, bool> until)
    {
        for (var i = 0; i < 200 && !until(presenter.State); i++)
            await Task.Delay(25);
        Assert.True(until(presenter.State));
    }

    private sealed class Store : IDailyReviewStore
    {
        public bool ReadFails { get; set; }
        public bool Empty { get; set; }
        public List<DailyReviewSave> Saved { get; } = [];
        public DailyReviewState? Session { get; set; }
        public List<DateOnly> Days { get; } = [];
        public DailyReviewAgain? Again { get; set; }

        public Task<DailyReviewAgain?> ReadAgainAsync(string owner, string language, DateOnly day, CancellationToken cancellationToken = default) => Task.FromResult(Again);

        public Task<DailyReviewDay?> ReadDayAsync(string owner, IPlanDateContext date, CancellationToken cancellationToken = default)
        {
            Days.Add(date.UserLocalDate);
            if (ReadFails)
                throw new InvalidOperationException("unreadable");
            DailyReviewWordInfo listen = new("listen", "듣다", "to listen", "verb", Misses: 2);
            return Task.FromResult<DailyReviewDay?>(new(new(owner, "Korean", "English", new(2030, 3, 10), new(2030, 3, 9), [],
                Empty ? [] : [listen],
                [
                    listen, new("read", "읽다", "to read", "verb"), new("win", "이기다", "to win", "verb"), new("make", "만들다", "to make", "verb"),
                    new("cup", "컵", "cup", "noun"),
                ], [listen]), Session, null, false, [], new HashSet<string>()));
        }

        public Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            Saved.Add(save);
            return Task.FromResult(true);
        }
    }

    private sealed class Help : IDailyReviewLanguageHelp
    {
        public string? Phrase { get; set; }
        public List<string> Graded { get; } = [];
        public string? Note { get; set; }
        public bool HangNote { get; set; }
        public string? Translation { get; set; }

        public Task<BulkTranslationResponse?> TranslateAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult(Translation is null ? null
            : new BulkTranslationResponse { Translations = [new() { TargetLanguageTerm = "이 노래가 익숙해요.", NativeLanguageTerm = Translation }] });

        public async Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken)
        {
            if (HangNote)
                await new TaskCompletionSource().Task;
            return Note;
        }

        /// <summary>Hangs without watching the token, as a stuck socket can.</summary>
        public TaskCompletionSource? Hang { get; set; }

        public async Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word, string targetLanguage,
            string nativeLanguage, CancellationToken cancellationToken)
        {
            Graded.Add(sentence);
            if (Hang is { } hang)
                await hang.Task;
            return new(true, "Good.", null);
        }

        public Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult(Phrase);
    }

    private sealed class Microphone : INativeVoiceAudio
    {
        public bool Allowed { get; set; } = true;
        public Action<byte[]>? Capture { get; private set; }

        public Task<bool> RequestMicrophoneAsync(CancellationToken cancellationToken) => Task.FromResult(Allowed);

        public Task StartAsync(Action<byte[]> microphone, Action<double> level, Action playbackIdle)
        {
            Capture = microphone;
            return Task.CompletedTask;
        }

        public void Play(byte[] pcm16) { }
        public void ClearPlayback() { }
        public void Stop() { }
    }
}
