using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Shadowing source contract (activities.md 1.1-1.3 and 8) on the shared
/// activity foundation, against real SQLite: content modes, translation toggle,
/// speed, navigation, playback state, audio unavailable/failed, owner refusal,
/// and plan/ad-hoc timer rows for both Shadowing and Listening plan cards.
/// </summary>
public sealed class NativeShadowingPresenterTests
{
    private const string Route = NativeActivityCatalog.Shadowing;

    [Fact]
    public void Catalog_RegistersShadowingForShadowingAndListeningPlanTypes()
    {
        var definition = NativeActivityCatalog.ForRoute(Route);
        Assert.NotNull(definition);
        Assert.Equal(PlanActivityType.Shadowing, definition.TimerType);
        Assert.Same(definition, NativeActivityCatalog.ForPlanType(PlanActivityType.Listening));
        Assert.Same(definition, NativeActivityCatalog.ForPlanType(PlanActivityType.Shadowing));
        Assert.True(definition.TimerRecordsSkill);
        Assert.False(NativeActivityCatalog.IsVocabularyDriven(PlanActivityType.Shadowing));
        Assert.Contains(NativeDashboardPresenter.ChooseOwnActivities, tile => tile.Route == Route);
    }

    [Theory]
    [InlineData(nameof(PlanActivityType.Shadowing))]
    [InlineData(nameof(PlanActivityType.Listening))]
    public async Task PlanCard_StartsTheTimerWithTheCardTypeAndExitSavesItsRow(string type)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (type, fixture.ResourceId(NativeSliceFixture.UserA), null, 15, 2));
        await SignInAsync(fixture);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        var card = plan.Cards.Single(item => item.Activity.ToString() == type);
        using (var lease = fixture.PlanLease(NativeSliceFixture.UserA))
            Assert.True(await lease.Service.UpdateProgressAsync(plan.PlanDate!.Value, card.Id, 2));

        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        Assert.Equal(Route, launch.Route);
        Assert.Equal([fixture.ResourceId(NativeSliceFixture.UserA)], launch.ResourceIds.ToArray());
        Assert.Equal(Enum.Parse<PlanActivityType>(type), launch.ActivityType);

        var (presenter, _, player) = Create(fixture);
        using (presenter)
        {
            var state = await presenter.OpenAsync(launch);
            Assert.Equal(NativePhase.Ready, state.Phase);
            Assert.Equal(3, state.Count);
            var exit = await presenter.ExitAsync();
            Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
            Assert.Null(exit.ErrorKey);
        }
        var (row, _) = await fixture.RowsAsync(NativeSliceFixture.UserA, card.Id);
        Assert.Equal(type, row.ActivityType);
        // The validated timer resumed 2 saved minutes; exit saves, never resets.
        Assert.Equal(2, row.MinutesSpent);
        // Shadowing writes no vocabulary progress (source: plan minutes only).
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
    }

    [Fact]
    public async Task VocabularyMode_UsesAsIsTermsAndTheSourcePromptForWordsInSourceOrder()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SetLexicalTypeAsync(fixture, fixture.WordId(NativeSliceFixture.UserA, 0), LexicalUnitType.Word);
        await SignInAsync(fixture);
        var ai = new ScratchShadowingAi
        {
            Response = new()
            {
                Sentences =
                [
                    new() { TargetLanguageText = "가방이 어디 있어요?", NativeLanguageText = "Where is the bag?",
                        PronunciationNotes = "Rising intonation at the end." }
                ]
            }
        };
        var (presenter, speech, player) = Create(fixture, ai);
        using var _ = presenter;

        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(3, state.Count);
        // Phrase/Sentence/Unknown terms first (as-is, no notes), then AI sentences.
        Assert.All(state.Sentences.Take(2), sentence =>
        {
            Assert.StartsWith("target-", sentence.TargetText);
            Assert.StartsWith("native-", sentence.NativeText);
            Assert.Null(sentence.PronunciationNotes);
        });
        Assert.Equal("가방이 어디 있어요?", state.Sentences[2].TargetText);
        Assert.Equal("Rising intonation at the end.", state.Sentences[2].PronunciationNotes);
        Assert.Equal(NativeSliceFixture.UserA, ai.LastOwner);
        Assert.Contains("I am a English speaker learning Korean", ai.LastPrompt);
        Assert.Contains("target-native-owner-a-0", ai.LastPrompt);
        Assert.DoesNotContain("target-native-owner-a-1", ai.LastPrompt);
        // First sentence audio is prepared without autoplay.
        Assert.Equal(0, state.Index);
        Assert.True(state.HasAudio);
        Assert.False(state.IsPlaying);
        Assert.False(state.IsBuffering);
        Assert.Equal([(NativeSliceFixture.UserA, state.Sentences[0].TargetText, "Korean")], speech.Requests);
        Assert.Empty(player.Rates);
    }

    [Fact]
    public async Task TranscriptMode_ExtractsSentencesWithoutTranslationOrAi()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var resource = await db.LearningResources.SingleAsync(row =>
                row.Id == fixture.ResourceId(NativeSliceFixture.UserA));
            resource.Transcript = "저는 매일 아침 학교에 가요. 오늘은 하늘이 정말 맑고 파랗습니다. 친구와 같이 점심을 먹었어요.";
            await db.SaveChangesAsync();
        }
        await SignInAsync(fixture);
        var ai = new ScratchShadowingAi();
        var (presenter, _, _) = Create(fixture, ai);
        using var _ = presenter;

        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(3, state.Count);
        Assert.All(state.Sentences, sentence =>
        {
            Assert.False(sentence.HasTranslation);
            Assert.Null(sentence.PronunciationNotes);
        });
        Assert.Equal(0, ai.Calls);
        // No translation: the toggle cannot reveal anything.
        state = await presenter.ToggleTranslationAsync();
        Assert.False(state.ShowTranslation);
    }

    // Issue 489: a touch on the waveform can land in the clip's last tenth of a second, which
    // Play took for a finished clip and started again.
    [Fact]
    public async Task Play_GoesOnFromAPointChosenNearTheEnd_AndStartsAFinishedClipAgain()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var (presenter, _, player) = Create(fixture);
        using var owned = presenter;
        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.True(state.HasAudio);
        Assert.False(state.IsPlaying);

        // Paused at 0.98 of a four-second clip (3.92 s): Play goes on from there.
        state = await presenter.SeekAsync(0.98);
        Assert.Equal(0.98, state.Position, 3);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal(0.98, player.LastSeek, 3);
        Assert.Equal(3.92, player.PositionSeconds, 3);
        Assert.Equal(0.98, state.Position, 3);

        // The clip then ends by itself: Play starts it again.
        player.Finish();
        state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.Equal(1, state.Position);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal(0, player.LastSeek);
        Assert.Equal(0, state.Position);

        // Paused by the learner inside the last tenth of a second (the seek was made while
        // playing, so the position is where playback was): as before, Play starts the clip again.
        state = await presenter.SeekAsync(0.98);
        Assert.True(state.IsPlaying);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.False(state.IsPlaying);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal(0, player.LastSeek);

        // A touch at the very end leaves nothing to play: Play starts the clip again.
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.False(state.IsPlaying);
        state = await presenter.SeekAsync(1);
        Assert.Equal(1, state.Position);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal(0, player.LastSeek);

        // A screen reader's step moves the play head by a fraction from where it is, kept
        // inside the clip.
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.False(state.IsPlaying);
        state = await presenter.SeekByAsync(0.1);
        Assert.Equal(0.1, state.Position, 3);
        Assert.Equal(0.1, player.LastSeek, 3);
        state = await presenter.SeekByAsync(-0.5);
        Assert.Equal(0, state.Position);
        state = await presenter.SeekByAsync(2);
        Assert.Equal(1, state.Position);
    }

    // Issue 497: the Android waveform is one adjustable control to TalkBack. Its set-progress
    // action seeks to the value it names; the value a reader hears follows the play head.
    [Fact]
    public async Task ScreenReaderAdjustment_MovesThePlayHeadAndTheValueItReads()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var (presenter, _, player) = Create(fixture);
        using var owned = presenter;
        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.Equal("0:00.0 / 0:04.0", NativeShadowingWaveform.PositionValue(state));

        // Paused: one adjustment step from the start is a tenth of the four-second clip.
        var step = 1d / (NativeShadowingWaveform.AdjustStepCount + 1);
        state = await presenter.SeekAsync(step);
        Assert.Equal(0.4, player.PositionSeconds, 3);
        Assert.Equal("0:00.4 / 0:04.0", NativeShadowingWaveform.PositionValue(state));

        // Playing: the same action moves the head and playback goes on.
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        state = await presenter.SeekAsync(5 * step);
        Assert.True(state.IsPlaying);
        Assert.Equal(2, player.PositionSeconds, 3);
        Assert.Equal("0:02.0 / 0:04.0", NativeShadowingWaveform.PositionValue(state));
    }

    [Fact]
    public async Task Controls_FollowTheSourceTranslationSpeedPlaybackAndNavigationRules()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var (presenter, speech, player) = Create(fixture);
        using var _ = presenter;
        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.False(state.CanGoPrevious);
        Assert.True(state.CanGoNext);
        Assert.False(state.ShowTranslation);
        Assert.Equal(NativeShadowingSpeed.Normal, state.Speed);

        state = await presenter.ToggleTranslationAsync();
        Assert.True(state.ShowTranslation);

        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal([NativeShadowingSpeed.Normal], player.Rates);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.False(state.IsPlaying);

        // Speed change reloads the sentence audio and autoplays at the new rate.
        state = await Settled(presenter, presenter.SetSpeedAsync(NativeShadowingSpeed.Slow));
        Assert.Equal(NativeShadowingSpeed.Slow, state.Speed);
        Assert.True(state.IsPlaying);
        Assert.Equal(NativeShadowingSpeed.Slow, player.Rates[^1]);
        Assert.Equal(2, speech.Requests.Count);

        state = await presenter.SeekAsync(0.5);
        Assert.Equal(0.5, state.Position, 3);
        Assert.Equal(0.5, player.LastSeek, 3);

        // Playback reaching the end stops; Play then replays from the start.
        player.Finish();
        state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.Equal(1, state.Position);
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.IsPlaying);
        Assert.Equal(0, player.LastSeek);

        // Next stops audio, hides the translation, and prepares without autoplay; speed is kept.
        state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(1, state.Index);
        Assert.False(state.ShowTranslation);
        Assert.False(state.IsPlaying);
        Assert.True(state.HasAudio);
        Assert.Equal(0, state.Position);
        Assert.Equal(NativeShadowingSpeed.Slow, state.Speed);
        Assert.Equal(state.Sentences[1].TargetText, speech.Requests[^1].Text);
        state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(2, state.Index);
        Assert.False(state.CanGoNext);
        state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(2, state.Index);
        state = await Settled(presenter, presenter.PreviousAsync());
        Assert.Equal(1, state.Index);
        Assert.True(state.CanGoPrevious);

        await presenter.ExitAsync();
        // Every command is refused after Back.
        var after = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.Equal(NativeDestination.TodaysPlan, after.Destination);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task UnavailableAudio_ShowsOfflineOrFailedAndPlayRetries()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 2);
        await SignInAsync(fixture);
        var (presenter, speech, player) = Create(fixture);
        using var _ = presenter;
        speech.Status = NativeSpeechClipStatus.Offline;

        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(NativeShadowingAudioIssue.Offline, state.AudioIssue);
        Assert.False(state.HasAudio);
        // The target sentence stays visible without audio.
        Assert.NotNull(state.Current);

        speech.Status = NativeSpeechClipStatus.Failed;
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.Equal(NativeShadowingAudioIssue.Failed, state.AudioIssue);
        Assert.False(state.IsPlaying);

        speech.Status = NativeSpeechClipStatus.Ready;
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.Equal(NativeShadowingAudioIssue.None, state.AudioIssue);
        Assert.True(state.IsPlaying);
        Assert.Equal(3, speech.Requests.Count);

        player.Decodes = false;
        state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(NativeShadowingAudioIssue.Failed, state.AudioIssue);
    }

    [Fact]
    public async Task EmptyAndFailedContent_OfferOnlyGoBack()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        await SignInAsync(fixture);
        var (empty, _, _) = Create(fixture);
        using (empty)
        {
            var state = await empty.OpenAsync(ChooseOwnLaunch(fixture));
            Assert.Equal(NativePhase.Empty, state.Phase);
            Assert.Equal(NativeShadowingText.NoSentences, state.ErrorKey);
            Assert.Equal(NativeDestination.TodaysPlan, (await empty.ExitAsync()).Destination);
        }

        // No resource selected: source returns silently to "No sentences".
        var (noResource, _, _) = Create(fixture);
        using (noResource)
        {
            var launch = ChooseOwnLaunch(fixture) with { ResourceIds = [] };
            Assert.Equal(NativePhase.Empty, (await noResource.OpenAsync(launch)).Phase);
        }

        using var second = new NativeSliceFixture();
        await second.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SetLexicalTypeAsync(second, second.WordId(NativeSliceFixture.UserA, 0), LexicalUnitType.Word);
        await SignInAsync(second);
        var (failed, _, _) = Create(second, new ScratchShadowingAi { Throws = true });
        using (failed)
        {
            var state = await failed.OpenAsync(ChooseOwnLaunch(second));
            Assert.Equal(NativePhase.Error, state.Phase);
            Assert.Equal(NativeShadowingText.LoadFailed, state.ErrorKey);
        }
    }

    [Fact]
    public async Task AbsentChangedOrForeignOwner_FailsClosedWithoutAudioOrForeignRows()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 2);
        await fixture.SeedAsync(NativeSliceFixture.UserB, wordCount: 2);
        await SignInAsync(fixture);

        var (foreign, foreignSpeech, _) = Create(fixture);
        using (foreign)
        {
            var refused = await foreign.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserB));
            Assert.Equal(NativePhase.Blocked, refused.Phase);
            Assert.Empty(foreignSpeech.Requests);
        }

        // A launch for the owner that names a foreign resource finds nothing.
        var (stale, staleSpeech, _) = Create(fixture);
        using (stale)
        {
            var state = await stale.OpenAsync(ChooseOwnLaunch(fixture) with {
                ResourceIds = [fixture.ResourceId(NativeSliceFixture.UserB)] });
            Assert.Equal(NativePhase.Empty, state.Phase);
            Assert.Empty(staleSpeech.Requests);
            await stale.ExitAsync();
        }

        var (presenter, speech, player) = Create(fixture);
        using var _ = presenter;
        var open = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.Equal(NativePhase.Ready, open.Phase);
        await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(player.IsPlaying);
        fixture.LoseOwner();

        var blocked = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(NativePhase.Blocked, blocked.Phase);
        Assert.False(player.IsPlaying);
        Assert.Single(speech.Requests);

        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.DailyPlanCompletions.AnyAsync(row =>
            row.UserProfileId == NativeSliceFixture.UserB));
    }

    [Fact]
    public async Task Speech_UsesTheOwnersCacheAndReportsOfflineWhenUncached()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var provider = fixture.Provider;
        var history = new StreamHistoryRepository(provider,
            NullLogger<StreamHistoryRepository>.Instance);
        var speech = new NativeShadowingSpeech(
            provider.GetRequiredService<NativeActivityOwner>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IConnectivityService>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IFileSystemService>(),
            provider.GetRequiredService<SentenceStudio.Services.SpeechVoicePreferences>(),
            history, NullLogger<NativeShadowingSpeech>.Instance);

        fixture.SetConnectivity(false);
        var offline = await speech.GetAsync(NativeSliceFixture.UserA, "안녕하세요 여러분", "Korean", default);
        Assert.Equal(NativeSpeechClipStatus.Offline, offline.Status);

        var directory = Path.Combine(fixture.Root, "AudioCache");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "cached.mp3");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var voice = provider.GetRequiredService<SentenceStudio.Services.SpeechVoicePreferences>()
            .GetVoiceForLanguage("Korean");
        await history.SaveStreamHistoryAsync(new StreamHistory
        {
            UserProfileId = NativeSliceFixture.UserA,
            Phrase = "안녕하세요 여러분",
            VoiceId = voice,
            // Stored under an older sandbox path: resolved by file name in today's cache.
            AudioFilePath = Path.Combine("/old-sandbox/Documents/AudioCache", "cached.mp3"),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        var cached = await speech.GetAsync(NativeSliceFixture.UserA, "안녕하세요 여러분", "Korean", default);
        Assert.Equal(NativeSpeechClipStatus.Ready, cached.Status);
        Assert.Equal([1, 2, 3], cached.Audio);

        fixture.LoseOwner();
        Assert.Equal(NativeSpeechClipStatus.Failed,
            (await speech.GetAsync(NativeSliceFixture.UserA, "안녕하세요 여러분", "Korean", default)).Status);
        // Task-owned scratch: the fixture removes only its own database files.
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Speech_ACallerThatLeftDuringSynthesis_CachesNothing()
    {
        // The cache write belongs to the caller's operation: a clip that arrives after Back (or
        // a disposed presenter) is not written, so nothing outlives the page in the app's folder.
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var provider = fixture.Provider;
        var history = new StreamHistoryRepository(provider,
            NullLogger<StreamHistoryRepository>.Instance);
        using var leaving = new CancellationTokenSource();
        var speech = new NativeShadowingSpeech(
            provider.GetRequiredService<NativeActivityOwner>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IConnectivityService>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IFileSystemService>(),
            provider.GetRequiredService<SentenceStudio.Services.SpeechVoicePreferences>(),
            history, NullLogger<NativeShadowingSpeech>.Instance,
            new LeavesDuringSynthesis(leaving), new ScratchSignedIn());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            speech.GetAsync(NativeSliceFixture.UserA, "안녕하세요 여러분", "Korean", leaving.Token));

        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "AudioCache")));
        var voice = provider.GetRequiredService<SentenceStudio.Services.SpeechVoicePreferences>()
            .GetVoiceForLanguage("Korean");
        Assert.Null(await history.GetStreamHistoryByPhraseAndVoiceAsync("안녕하세요 여러분", voice));
    }

    /// <summary>The learner leaves while the clip is synthesized; the clip still arrives.</summary>
    private sealed class LeavesDuringSynthesis(CancellationTokenSource leaving) : INativeQuizSpeechSource
    {
        public Task<Stream?> SynthesizeAsync(
            string owner, string promptText, string voiceId, CancellationToken cancellationToken)
        {
            leaving.Cancel();
            return Task.FromResult<Stream?>(new IgnoresCancellation([1, 2, 3]));
        }

        public Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
            string owner, string language, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NativeQuizVoice>>([]);
    }

    /// <summary>A response body already in memory (reading it is not cut short).</summary>
    private sealed class IgnoresCancellation(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer, CancellationToken.None);
    }

    private static (NativeShadowingPresenter Presenter, ScratchShadowingSpeech Speech, ScratchShadowingPlayer Player)
        Create(NativeSliceFixture fixture, ScratchShadowingAi? ai = null)
    {
        var provider = fixture.Provider;
        var owner = provider.GetRequiredService<NativeActivityOwner>();
        var content = new NativeShadowingContent(owner,
            provider.GetRequiredService<LearningResourceRepository>(),
            provider.GetRequiredService<UserProfileRepository>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<NativeShadowingContent>.Instance, ai ?? new ScratchShadowingAi());
        var speech = new ScratchShadowingSpeech();
        var player = new ScratchShadowingPlayer();
        var presenter = new NativeShadowingPresenter(owner,
            provider.GetRequiredService<NativeActivityTimer>(), content, speech, player,
            provider.GetRequiredService<NativePendingWrites>(),
            NullLogger<NativeShadowingPresenter>.Instance)
        {
            TickInterval = TimeSpan.FromMilliseconds(10)
        };
        return (presenter, speech, player);
    }

    [Fact]
    public async Task ExitDuringAHungSentenceLoad_ReturnsAtOnceAndSavesTheTimerRow()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SetLexicalTypeAsync(fixture, fixture.WordId(NativeSliceFixture.UserA, 0), LexicalUnitType.Word);
        await SignInAsync(fixture);
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ScratchShadowingAi { Hang = hang };
        var (presenter, speech, _) = Create(fixture, ai);
        using var _ = presenter;

        var open = presenter.OpenAsync(ChooseOwnLaunch(fixture));
        await WaitAsync(presenter, _ => ai.Calls > 0);
        Assert.Equal(NativePhase.Loading, presenter.State.Phase);

        var exit = await presenter.ExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        // The abandoned load never reopens the activity or prepares audio.
        hang.SetResult(true);
        await open;
        Assert.Equal(NativeDestination.TodaysPlan, presenter.State.Destination);
        Assert.Empty(speech.Requests);

        using var scope = fixture.Scope();
        var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlanCompletions.AsNoTracking()
            .SingleAsync(item => item.UserProfileId == NativeSliceFixture.UserA);
        Assert.StartsWith("adhoc-", row.PlanItemId);
        Assert.Equal(nameof(PlanActivityType.Shadowing), row.ActivityType);
    }

    [Fact]
    public async Task Back_ReturnsItsDestinationToTheLoad_EvenWhenTheLoadResumesFirst()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SetLexicalTypeAsync(fixture, fixture.WordId(NativeSliceFixture.UserA, 0), LexicalUnitType.Word);
        await SignInAsync(fixture);
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ScratchShadowingAi { Hang = hang };
        var (presenter, speech, _) = Create(fixture, ai);
        using var _ = presenter;
        var published = new List<NativeShadowingState>();
        presenter.StateChanged += published.Add;

        var open = presenter.OpenAsync(ChooseOwnLaunch(fixture));
        await WaitAsync(presenter, _ => ai.Calls > 0);
        // The load finishes while Back is between its cancel and its gate.
        ExitRace.HoldExitUntil(presenter.ExitFence, () =>
        {
            hang.SetResult(true);
            return open;
        });
        var exit = await presenter.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var late = await open.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Equal(NativeDestination.TodaysPlan, late.Destination);
        Assert.Equal(NativeDestination.TodaysPlan, published[^1].Destination);
        Assert.Empty(speech.Requests);
    }

    [Fact]
    public async Task AudioPreparation_NeverBlocksNavigationOrBackAndAlwaysEndsBuffering()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var (presenter, speech, player) = Create(fixture);
        using var _ = presenter;
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        speech.Hang = hang;

        // Open returns with the first sentence while its audio is still being fetched.
        var state = await presenter.OpenAsync(ChooseOwnLaunch(fixture)).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.True(state.IsBuffering);
        state = await presenter.NextAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, state.Index);
        Assert.True(state.IsBuffering);
        hang.SetResult(true);
        state = await Settled(presenter, Task.FromResult(state));
        Assert.False(state.IsBuffering);
        Assert.True(state.HasAudio);
        Assert.Equal(state.Sentences[1].TargetText, speech.Requests[^1].Text);

        // A cancelled caller token does not abandon the fetch half way.
        speech.Hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var caller = new CancellationTokenSource())
        {
            state = await presenter.SetSpeedAsync(NativeShadowingSpeed.Slow, caller.Token);
            Assert.True(state.IsBuffering);
            caller.Cancel();
        }
        speech.Hang.SetResult(true);
        state = await Settled(presenter, Task.FromResult(state));
        Assert.False(state.IsBuffering);
        Assert.True(state.IsPlaying);
        Assert.Equal(NativeShadowingSpeed.Slow, player.Rates[^1]);

        // Back during a hung fetch returns at once and stops the audio.
        speech.Hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        state = await presenter.PreviousAsync();
        Assert.True(state.IsBuffering);
        var exit = await presenter.ExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        speech.Hang.SetResult(true);
        await presenter.AudioTask;
        Assert.Equal(NativeDestination.TodaysPlan, presenter.State.Destination);
        Assert.False(player.IsPlaying);
    }

    /// <summary>Commands return before their audio is ready; await the background preparation too.</summary>
    private static async Task<NativeShadowingState> Settled(
        NativeShadowingPresenter presenter, Task<NativeShadowingState> command)
    {
        await command;
        await presenter.AudioTask;
        return presenter.State;
    }

    private static async Task<NativeShadowingState> WaitAsync(
        NativeShadowingPresenter presenter, Func<NativeShadowingState, bool> condition)
    {
        for (var i = 0; i < 200 && !condition(presenter.State); i++)
            await Task.Delay(10);
        Assert.True(condition(presenter.State));
        return presenter.State;
    }

    private static NativeActivityLaunch ChooseOwnLaunch(
        NativeSliceFixture fixture, string owner = NativeSliceFixture.UserA) =>
        new(Route, owner, new DateOnly(2026, 9, 28), null,
            [fixture.ResourceId(owner)], null, [], false, fixture.ResourceId(owner),
            PlanActivityType.Shadowing);

    private static async Task SetLexicalTypeAsync(NativeSliceFixture fixture, string wordId, LexicalUnitType type)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = await db.VocabularyWords.SingleAsync(row => row.Id == wordId);
        word.LexicalUnitType = type;
        await db.SaveChangesAsync();
    }

    private static async Task SignInAsync(NativeSliceFixture fixture) =>
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
}

internal sealed class ScratchShadowingAi : IOwnerBoundNativeAiGateway
{
    public ShadowingSentencesResponse? Response { get; set; } = new();
    public bool Throws { get; set; }
    public int Calls { get; private set; }
    public string? LastOwner { get; private set; }
    public string? LastPrompt { get; private set; }

    /// <summary>When set, a call hangs until it completes, ignoring cancellation (a hung gateway).</summary>
    public TaskCompletionSource<bool>? Hang { get; set; }

    public async Task<T?> SendPromptAsync<T>(string owner, string prompt, CancellationToken cancellationToken)
    {
        Calls++;
        LastOwner = owner;
        LastPrompt = prompt;
        if (Hang is { } hang)
            await hang.Task;
        if (Throws)
            throw new HttpRequestException("Scratch AI unavailable.");
        return (T?)(object?)Response;
    }
}

internal sealed class ScratchShadowingSpeech : INativeShadowingSpeech
{
    public NativeSpeechClipStatus Status { get; set; } = NativeSpeechClipStatus.Ready;
    public List<(string Owner, string Text, string Language)> Requests { get; } = [];
    /// <summary>When set, each request hangs until it completes, ignoring cancellation.</summary>
    public TaskCompletionSource<bool>? Hang { get; set; }

    public async Task<NativeSpeechClip> GetAsync(
        string owner, string text, string language, CancellationToken cancellationToken)
    {
        Requests.Add((owner, text, language));
        if (Hang is { } hang)
            await hang.Task;
        return new NativeSpeechClip(Status,
            Status == NativeSpeechClipStatus.Ready ? [1, 2, 3] : null);
    }
}

internal sealed class ScratchShadowingPlayer : INativeShadowingPlayer
{
    private double _position;
    public bool Decodes { get; set; } = true;
    public int Loaded { get; private set; }
    public List<float> Rates { get; } = [];
    public double LastSeek { get; private set; } = -1;
    public bool IsLoaded { get; private set; }
    public bool IsPlaying { get; private set; }
    public double DurationSeconds => IsLoaded ? 4 : 0;
    public double PositionSeconds => _position;
    public event Action? Ended;

    public bool Load(byte[] audio)
    {
        IsPlaying = false;
        IsLoaded = Decodes && audio.Length > 0;
        _position = 0;
        if (IsLoaded) Loaded++;
        return IsLoaded;
    }

    public bool Play(float rate)
    {
        if (!IsLoaded) return false;
        Rates.Add(rate);
        IsPlaying = true;
        return true;
    }

    public void Pause() => IsPlaying = false;

    public void Seek(double fraction)
    {
        LastSeek = fraction;
        _position = fraction * DurationSeconds;
    }

    public void Stop()
    {
        IsPlaying = false;
        IsLoaded = false;
        _position = 0;
    }

    public void Finish()
    {
        _position = DurationSeconds;
        IsPlaying = false;
        Ended?.Invoke();
    }

    public void Dispose() => Stop();
}
