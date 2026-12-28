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

        // A speed change keeps the paused clip where it is (Captain, 2026-12-26): no new fetch,
        // no restart, and the next Play uses the new rate.
        state = await Settled(presenter, presenter.SetSpeedAsync(NativeShadowingSpeed.Slow));
        Assert.Equal(NativeShadowingSpeed.Slow, state.Speed);
        Assert.False(state.IsPlaying);
        Assert.Single(speech.Requests);
        Assert.Equal(1, player.Loaded);
        state = await presenter.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(NativeShadowingSpeed.Slow, player.Rates[^1]);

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

    private const string TimedPhrase = "안녕하세요 여러분";

    private static (NativeShadowingSpeech Speech, StreamHistoryRepository History, string Voice) TimedSpeech(
        NativeSliceFixture fixture, INativeQuizSpeechSource source)
    {
        var provider = fixture.Provider;
        var history = new StreamHistoryRepository(provider, NullLogger<StreamHistoryRepository>.Instance);
        var voices = provider.GetRequiredService<SentenceStudio.Services.SpeechVoicePreferences>();
        var speech = new NativeShadowingSpeech(
            provider.GetRequiredService<NativeActivityOwner>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IConnectivityService>(),
            provider.GetRequiredService<SentenceStudio.Abstractions.IFileSystemService>(),
            voices, history, NullLogger<NativeShadowingSpeech>.Instance, source, new ScratchSignedIn());
        return (speech, history, voices.GetVoiceForLanguage("Korean"));
    }

    [Fact]
    public async Task TimedSpeech_KeepsTheClipAndItsTimingsAndServesBothFromTheCache()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var source = new TimedSource();
        var (speech, history, voice) = TimedSpeech(fixture, source);

        var first = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);
        Assert.Equal(NativeSpeechClipStatus.Ready, first.Status);
        Assert.Equal(TimedPhrase.Length, first.Timings!.Count);
        Assert.Equal(1, source.TimedCalls);
        var entry = await history.GetStreamHistoryByPhraseAndVoiceAsync(TimedPhrase, voice);
        Assert.NotNull(entry);
        Assert.True(File.Exists(entry!.AudioFilePath + ".timings.json"));

        // Offline now: the clip and its timings both come from the cache, through the generated JSON.
        fixture.SetConnectivity(false);
        var again = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);
        Assert.Equal(first.Audio, again.Audio);
        Assert.Equal(first.Timings!.Select(c => (c.Char, c.StartMs, c.EndMs)),
            again.Timings!.Select(c => (c.Char, c.StartMs, c.EndMs)));
        Assert.Equal(1, source.TimedCalls);
        Directory.Delete(Path.Combine(fixture.Root, "AudioCache"), recursive: true);
    }

    [Fact]
    public async Task TimedSpeech_AClipCachedWithoutTimingsIsMadeAgainInPlaceOrPlaysAsItIsWhenThatFails()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var source = new TimedSource { Answers = false };
        var (speech, history, voice) = TimedSpeech(fixture, source);
        var directory = Path.Combine(fixture.Root, "AudioCache");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "older.mp3");
        await File.WriteAllBytesAsync(path, [9, 9, 9]);
        await history.SaveStreamHistoryAsync(new StreamHistory
        {
            UserProfileId = NativeSliceFixture.UserA, Phrase = TimedPhrase, VoiceId = voice,
            AudioFilePath = path, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        var entry = await history.GetStreamHistoryByPhraseAndVoiceAsync(TimedPhrase, voice);

        // The server cannot time it (an older server): the old clip plays without timings.
        var old = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);
        Assert.Equal([9, 9, 9], old.Audio);
        Assert.Null(old.Timings);
        Assert.Equal(1, source.TimedCalls);
        Assert.Equal(0, source.PlainCalls);

        // Now it can: the clip is replaced in place with the timed one, the synced entry unchanged.
        source.Answers = true;
        var timed = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);
        Assert.Equal(TimedSource.Audio, timed.Audio);
        Assert.NotNull(timed.Timings);
        Assert.Equal(TimedSource.Audio, await File.ReadAllBytesAsync(path));
        Assert.True(File.Exists(path + ".timings.json"));
        var after = await history.GetStreamHistoryByPhraseAndVoiceAsync(TimedPhrase, voice);
        Assert.Equal(entry!.Id, after!.Id);
        Assert.Equal(entry.UpdatedAt, after.UpdatedAt);
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task TimedSpeech_TimingsForOtherTextAreNotUsedAndTheUntimedPathPlays()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var source = new TimedSource { ForText = "다른 문장" };
        var (speech, _, _) = TimedSpeech(fixture, source);

        var clip = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);

        Assert.Equal(NativeSpeechClipStatus.Ready, clip.Status);
        Assert.Null(clip.Timings);
        Assert.Equal(1, source.PlainCalls);
        Directory.Delete(Path.Combine(fixture.Root, "AudioCache"), recursive: true);
    }

    [Fact]
    public async Task TimedSpeech_CharactersThatDoNotSpellTheSentenceAreNotKept()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var source = new TimedSource { CharactersFor = "안녕" };
        var (speech, history, voice) = TimedSpeech(fixture, source);

        var clip = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);

        Assert.Equal(TimedSource.Audio, clip.Audio);
        Assert.Null(clip.Timings);
        Assert.Null(await history.GetStreamHistoryByPhraseAndVoiceAsync(TimedPhrase, voice));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "AudioCache"))
            && Directory.EnumerateFiles(Path.Combine(fixture.Root, "AudioCache"), "*.timings.json").Any());
    }

    [Fact]
    public async Task TimedSpeech_UnreachableServerWithoutACacheIsOffline()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture);
        var source = new TimedSource { Unreachable = true };
        var (speech, _, _) = TimedSpeech(fixture, source);

        var clip = await speech.GetTimedAsync(NativeSliceFixture.UserA, TimedPhrase, "Korean", default);

        Assert.Equal(NativeSpeechClipStatus.Offline, clip.Status);
        Assert.Equal(0, source.PlainCalls);
    }

    [Fact]
    public async Task TimedSpeech_ThatRunsOutOfTimePlaysThePlainClipThroughTheRealAdapter()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var server = new SlowTimingServer();
        var transport = new ServiceCollection();
        transport.AddHttpClient(OwnerBoundNativeAiGateway.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => server);
        using var handlers = transport.BuildServiceProvider();
        var reachability = new NativeServerReachability();
        var source = new NativeQuizSpeechSource(
            fixture.Provider.GetRequiredService<SentenceStudio.Services.IAuthService>(),
            fixture.Preferences, fixture.UserScope,
            handlers.GetRequiredService<IHttpMessageHandlerFactory>(),
            NullLogger<SentenceStudio.Services.Api.SpeechGatewayClient>.Instance,
            new Uri("https://api.example.invalid/"),
            reachability: reachability, timedTimeout: TimeSpan.FromMilliseconds(200));
        var (speech, _, _) = TimedSpeech(fixture, source);
        var (presenter, _, _) = Create(fixture, realSpeech: speech);
        using var _ = presenter;

        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));

        Assert.True(state.HasAudio);
        Assert.Equal(NativeShadowingAudioIssue.None, state.AudioIssue);
        Assert.False(state.HasWords);
        Assert.False(reachability.IsRecentlyUnreachable);
        Assert.Equal(1, server.TimedCalls);

        // The next sentence does not wait out the timing again.
        state = await Settled(presenter, presenter.NextAsync());
        Assert.True(state.HasAudio);
        Assert.Equal(1, server.TimedCalls);
        Assert.Equal(2, server.PlainCalls);

        // A plain request that gets no connection still counts as an unreachable server.
        server.Down = true;
        state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(NativeShadowingAudioIssue.Offline, state.AudioIssue);
        Assert.True(reachability.IsRecentlyUnreachable);

        // Play tries again at once when the server is back, inside the unreachable window.
        server.Down = false;
        state = await Settled(presenter, presenter.TogglePlaybackAsync());
        Assert.True(state.HasAudio);
        Assert.Equal(NativeShadowingAudioIssue.None, state.AudioIssue);
    }

    /// <summary>Never answers a timed request; answers a plain one at once.</summary>
    private sealed class SlowTimingServer : HttpMessageHandler
    {
        public int TimedCalls;
        public int PlainCalls;
        public bool Down { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
                throw new HttpRequestException("No connection.");
            if (request.RequestUri!.AbsolutePath.EndsWith("/synthesize-timestamped", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref TimedCalls);
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            Interlocked.Increment(ref PlainCalls);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { audioUrl = "data:audio/mpeg;base64,AQIDBA==" })
            };
        }
    }

    /// <summary>The speech API: timed answers for the asked text (or <see cref="ForText"/>), plain clips.</summary>
    private sealed class TimedSource : INativeQuizSpeechSource
    {
        public static readonly byte[] Audio = [4, 5, 6, 7];
        public bool Answers { get; set; } = true;
        public bool Unreachable { get; set; }
        public string? ForText { get; set; }
        /// <summary>Characters spelling this instead of the text (the fingerprint still matches).</summary>
        public string? CharactersFor { get; set; }
        public int TimedCalls { get; private set; }
        public int PlainCalls { get; private set; }

        public Task<Stream?> SynthesizeAsync(
            string owner, string promptText, string voiceId, CancellationToken cancellationToken)
        {
            PlainCalls++;
            return Task.FromResult<Stream?>(new MemoryStream([1, 2, 3]));
        }

        public Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
            string owner, string language, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NativeQuizVoice>>([]);

        public Task<SentenceStudio.Contracts.Speech.SynthesizeTimestampedResponse?> SynthesizeTimedAsync(
            string owner, string text, string voiceId, CancellationToken cancellationToken)
        {
            TimedCalls++;
            if (Unreachable)
                throw new HttpRequestException("unreachable");
            if (!Answers)
                return Task.FromResult<SentenceStudio.Contracts.Speech.SynthesizeTimestampedResponse?>(null);
            var spoken = ForText ?? text;
            return Task.FromResult<SentenceStudio.Contracts.Speech.SynthesizeTimestampedResponse?>(new()
            {
                AudioUrl = "data:audio/mpeg;base64," + Convert.ToBase64String(Audio),
                DurationSeconds = spoken.Length * 0.1,
                Characters = [.. (CharactersFor ?? spoken).Select((c, i) => new SentenceStudio.Contracts.Speech.CharacterTimestamp
                    { Char = c.ToString(), StartMs = i * 100, EndMs = (i + 1) * 100 })],
                VoiceId = voiceId,
                VoiceSubstituted = false,
                TranscriptSha256 = SentenceStudio.Services.Speech.TimestampedSpeech.TranscriptSha256(spoken)
            });
        }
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
        Create(NativeSliceFixture fixture, ScratchShadowingAi? ai = null, INativeClipWaveform? waveform = null,
            INativeShadowingSpeech? realSpeech = null)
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
            provider.GetRequiredService<NativeActivityTimer>(), content, realSpeech ?? speech, player,
            provider.GetRequiredService<NativePendingWrites>(),
            NullLogger<NativeShadowingPresenter>.Instance, waveform)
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

        // A cancelled caller token does not abandon the fetch half way (a speed tap with no clip
        // loaded prepares it and plays).
        speech.Hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        speech.Status = NativeSpeechClipStatus.Offline;
        speech.Hang.SetResult(true);
        state = await Settled(presenter, presenter.NextAsync());
        Assert.False(state.HasAudio);
        speech.Status = NativeSpeechClipStatus.Ready;
        speech.Hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var caller = new CancellationTokenSource())
        {
            state = await presenter.SetSpeedAsync(NativeShadowingSpeed.Slow, caller.Token);
            Assert.True(state.IsBuffering);
            await caller.CancelAsync();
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

    private static async Task<(NativeShadowingPresenter Presenter, ScratchShadowingPlayer Player, NativeShadowingState State)>
        OpenWithAudioAsync(NativeSliceFixture fixture, INativeClipWaveform? waveform = null)
    {
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture);
        var (presenter, _, player) = Create(fixture, waveform: waveform);
        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        Assert.True(state.HasAudio);
        return (presenter, player, state);
    }

    private const string WordSentence = "인터넷에는 나쁜 말을 하는 사람들이 참 많아요.";

    /// <summary>Opens on <see cref="WordSentence"/> (the AI sentence) with a timed clip.</summary>
    private static async Task<(NativeShadowingPresenter Presenter, ScratchShadowingPlayer Player, NativeShadowingState State)>
        OpenWithWordsAsync(NativeSliceFixture fixture, bool timed = true)
    {
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        // A single word gets an AI sentence; the other terms are spoken as they are.
        await SetLexicalTypeAsync(fixture, fixture.WordId(NativeSliceFixture.UserA, 0), LexicalUnitType.Word);
        await SignInAsync(fixture);
        var ai = new ScratchShadowingAi
        {
            Response = new ShadowingSentencesResponse
            {
                Sentences = [new() { TargetLanguageText = WordSentence, NativeLanguageText = "Many people say bad things online." }]
            }
        };
        var (presenter, speech, player) = Create(fixture, ai);
        speech.Timed = timed;
        var state = await Settled(presenter, presenter.OpenAsync(ChooseOwnLaunch(fixture)));
        // The seeded terms come first, the AI sentence after them.
        while (state.Current!.TargetText != WordSentence && state.CanGoNext)
            state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(WordSentence, state.Current!.TargetText);
        Assert.True(state.HasAudio);
        return (presenter, player, state);
    }

    private static int WordIndex(NativeShadowingState state, string text) =>
        state.Words.ToList().FindIndex(word => word.Text.StartsWith(text, StringComparison.Ordinal));

    [Fact]
    public async Task WordTap_WithoutASectionSeeksJustBeforeTheWordAndKeepsThePlayState()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, state) = await OpenWithWordsAsync(fixture);
        using var _ = presenter;
        Assert.Equal(["인터넷에는", "나쁜", "말을", "하는", "사람들이", "참", "많아요."], state.Words.Select(w => w.Text));

        var bad = state.Words[1];
        state = await presenter.TapWordAsync(1);
        Assert.False(state.IsPlaying);
        Assert.Equal(bad.Start - 0.05 / 4, state.Position, 6);
        Assert.Equal(state.Position, player.LastSeek, 6);

        await presenter.TogglePlaybackAsync();
        var people = WordIndex(state, "사람들이");
        state = await presenter.TapWordAsync(people);
        Assert.True(state.IsPlaying);
        Assert.True(player.IsPlaying);
        Assert.Equal(state.Words[people].Start - 0.05 / 4, state.Position, 6);
    }

    [Fact]
    public async Task WordTaps_WithASectionPickTheFirstWordThenSpanToTheSecondAndAThirdStartsOver()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, state) = await OpenWithWordsAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleSectionAsync();
        var cham = WordIndex(state, "참");
        var many = WordIndex(state, "많아요");
        var haneun = WordIndex(state, "하는");

        // "참" then "많아요" selects "참 많아요".
        state = await presenter.TapWordAsync(cham);
        Assert.Equal(["참"], InSection(state));
        state = await presenter.TapWordAsync(many);
        Assert.Equal(["참", "많아요."], InSection(state));
        Assert.Equal(state.SectionEnd, player.RangeEnd);
        Assert.Equal(state.SectionStart, state.Position, 6);

        // A third tap starts over; "많아요" then "하는" selects "하는 사람들이 참 많아요".
        state = await presenter.TapWordAsync(many);
        Assert.Equal(["많아요."], InSection(state));
        state = await presenter.TapWordAsync(haneun);
        Assert.Equal(["하는", "사람들이", "참", "많아요."], InSection(state));
    }

    [Fact]
    public async Task DraggingAMarker_StartsTheWordPickOverAndSnapsToAWordEdge()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, _, state) = await OpenWithWordsAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleSectionAsync();
        var cham = WordIndex(state, "참");
        await presenter.TapWordAsync(cham);

        // A drag ends the pick, and a release 60 ms from "말을"'s start edge lands on it.
        var edge = state.Words[2].Start - 0.05 / 4;
        state = await presenter.SetSectionStartAsync(edge + 0.06 / 4);
        Assert.Equal(edge, state.SectionStart, 9);
        state = await presenter.SetSectionStartAsync(edge + 0.2 / 4);
        Assert.Equal(edge + 0.2 / 4, state.SectionStart, 9);

        // The next tap is a first tap again: the section becomes just that word.
        state = await presenter.TapWordAsync(cham);
        Assert.Equal(["참"], InSection(state));
    }

    [Fact]
    public async Task WithoutTimings_WordsAreNotTappableAndEverythingElseWorks()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, _, state) = await OpenWithWordsAsync(fixture, timed: false);
        using var _ = presenter;
        Assert.False(state.HasWords);

        var position = state.Position;
        state = await presenter.TapWordAsync(0);
        Assert.Equal(position, state.Position);
        state = await presenter.ToggleSectionAsync();
        Assert.True(state.SectionOn);
        state = await presenter.SetSectionStartAsync(0.4);
        Assert.Equal(0.4, state.SectionStart, 9);
    }

    [Fact]
    public async Task SpokenWord_IsTheWordUnderThePlayheadWhilePlaying()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, state) = await OpenWithWordsAsync(fixture);
        using var _ = presenter;
        var people = WordIndex(state, "사람들이");
        await presenter.TapWordAsync(people);
        Assert.Equal(-1, presenter.State.SpokenWordIndex);

        await presenter.TogglePlaybackAsync();
        player.PlayTo((state.Words[people].Start + state.Words[people].End) / 2);
        state = await WaitAsync(presenter, s => s.SpokenWordIndex == people);
        Assert.True(state.IsPlaying);
    }

    private static string[] InSection(NativeShadowingState state) =>
        [.. state.Words.Where((_, i) => state.IsWordInSection(i)).Select(w => w.Text)];

    [Fact]
    public async Task SectionAndLoopOff_PlaysLikeTheSource()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, state) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        Assert.False(state.SectionOn);
        Assert.False(state.LoopOn);
        Assert.Equal(1.0, state.LoopPauseSeconds);

        state = await presenter.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        player.Finish();
        state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.Equal(1, state.Position);
        Assert.False(state.IsWaitingToRepeat);
    }

    [Fact]
    public async Task SectionOn_PlaysAToBOnceAndPlayAgainStartsAtA()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.SeekAsync(0.25);

        // Section on: A at the playhead, B at the clip end; the player is told where to stop.
        var state = await presenter.ToggleSectionAsync();
        Assert.True(state.SectionOn);
        Assert.Equal(0.25, state.SectionStart, 3);
        Assert.Equal(1, state.SectionEnd, 3);
        state = await presenter.SetSectionEndAsync(0.5);
        Assert.Equal(0.5, state.SectionEnd, 3);
        Assert.Equal(0.5, player.RangeEnd!.Value, 3);

        state = await presenter.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        player.PlayTo(0.6);
        state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.Equal(0.5, state.Position, 3);
        Assert.False(state.IsWaitingToRepeat);

        // Play at B starts again at A.
        state = await presenter.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(0.25, player.LastSeek, 3);
        Assert.Equal(0.25, state.Position, 3);
    }

    [Fact]
    public async Task Loop_RepeatsTheSectionAfterThePauseAndPauseDuringTheWaitCancelsIt()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.SeekAsync(0.25);
        await presenter.ToggleSectionAsync();
        await presenter.SetSectionEndAsync(0.75);
        var state = await presenter.ToggleLoopAsync();
        Assert.True(state.LoopOn);
        // 1 s, 1.5, 2, 0, 0.5: the chip goes round.
        foreach (var expected in new[] { 1.5, 2, 0, 0.5 })
        {
            state = await presenter.CycleLoopPauseAsync();
            Assert.Equal(expected, state.LoopPauseSeconds);
        }
        Assert.Equal(0.5, state.LoopPauseSeconds);

        await presenter.TogglePlaybackAsync();
        player.PlayTo(0.8);
        // B reached: the playhead rests at B and the button keeps showing Pause during the wait.
        state = await WaitAsync(presenter, s => s.IsWaitingToRepeat);
        Assert.True(state.IsPlaying);
        Assert.Equal(0.75, state.Position, 3);
        Assert.False(player.IsPlaying);
        // After the pause the section plays again from A.
        state = await WaitAsync(presenter, s => !s.IsWaitingToRepeat && player.IsPlaying);
        Assert.Equal(0.25, player.LastSeek, 3);
        Assert.True(state.IsPlaying);

        // Pause during the wait cancels the next pass.
        player.PlayTo(0.8);
        await WaitAsync(presenter, s => s.IsWaitingToRepeat);
        state = await presenter.TogglePlaybackAsync();
        Assert.False(state.IsPlaying);
        Assert.False(state.IsWaitingToRepeat);
        await Task.Delay(700);
        Assert.False(player.IsPlaying);
        Assert.False(presenter.State.IsPlaying);
    }

    [Fact]
    public async Task LoopWithoutASection_RepeatsTheWholeClipAndLoopOffLetsThePassFinish()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleLoopAsync();
        // Pause 0 s: 1 -> 1.5 -> 2 -> 0.
        for (var i = 0; i < 3; i++)
            await presenter.CycleLoopPauseAsync();
        Assert.Equal(0, presenter.State.LoopPauseSeconds);
        await presenter.TogglePlaybackAsync();
        player.Finish();
        await WaitAsync(presenter, _ => player.IsPlaying && player.LastSeek == 0);
        Assert.True(presenter.State.IsPlaying);

        // Loop off mid-play: this pass finishes, then playback stops.
        var state = await presenter.ToggleLoopAsync();
        Assert.False(state.LoopOn);
        Assert.True(state.IsPlaying);
        player.Finish();
        state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.False(state.IsWaitingToRepeat);
        Assert.Equal(1, state.Position);
    }

    [Fact]
    public async Task Markers_ClampToTheMinimumLengthAndTapsOutsideMoveTheNearerMarker()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleSectionAsync();
        await presenter.SetSectionStartAsync(0.4);
        // The clip is 4 s, so 0.3 s is 0.075 of it: B cannot come closer to A than that.
        var state = await presenter.SetSectionEndAsync(0.41);
        Assert.Equal(0.475, state.SectionEnd, 3);
        state = await presenter.SetSectionStartAsync(0.9);
        Assert.Equal(0.4, state.SectionStart, 3);

        // Outside the section a tap moves the nearer marker; inside it seeks. None of them plays.
        state = await presenter.TapWaveformAsync(0.1);
        Assert.Equal(0.1, state.SectionStart, 3);
        state = await presenter.TapWaveformAsync(0.9);
        Assert.Equal(0.9, state.SectionEnd, 3);
        state = await presenter.TapWaveformAsync(0.5);
        Assert.Equal(0.5, state.Position, 3);
        Assert.Equal(0.1, state.SectionStart, 3);
        Assert.Equal(0.9, state.SectionEnd, 3);
        Assert.False(state.IsPlaying);
        Assert.False(player.IsPlaying);

        // While playing, a tap or a marker move keeps playing; B moved before the playhead sends it to A.
        await presenter.TogglePlaybackAsync();
        state = await presenter.TapWaveformAsync(0.7);
        Assert.True(state.IsPlaying);
        state = await presenter.SetSectionEndAsync(0.6);
        Assert.True(state.IsPlaying);
        Assert.Equal(0.1, state.Position, 3);
        Assert.Equal(0.6, player.RangeEnd!.Value, 3);

        // Section off removes the markers and keeps the playhead; the clip plays on to its end.
        state = await presenter.ToggleSectionAsync();
        Assert.False(state.SectionOn);
        Assert.True(state.IsPlaying);
        Assert.Null(player.RangeEnd);
        Assert.Equal(0.1, state.Position, 3);
    }

    [Fact]
    public async Task SpeedChange_WhilePlayingKeepsTheSectionPositionAndPlayState()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.SeekAsync(0.3);
        await presenter.ToggleSectionAsync();
        await presenter.ToggleLoopAsync();
        await presenter.TogglePlaybackAsync();
        player.PlayTo(0.5);
        await WaitAsync(presenter, s => s.Position >= 0.49);

        var state = await presenter.SetSpeedAsync(NativeShadowingSpeed.Slow);
        Assert.Equal(NativeShadowingSpeed.Slow, state.Speed);
        Assert.True(state.IsPlaying);
        Assert.True(state.SectionOn);
        Assert.True(state.LoopOn);
        Assert.Equal(0.3, state.SectionStart, 3);
        Assert.Equal(0.5, player.PositionSeconds / player.DurationSeconds, 3);
        Assert.Equal(NativeShadowingSpeed.Slow, player.Rates[^1]);
        Assert.Equal(1, player.Loaded);
    }

    [Fact]
    public async Task NextAndPrevious_ClearTheSectionAndKeepLoopAndItsPause()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, _, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleSectionAsync();
        await presenter.ToggleLoopAsync();
        await presenter.CycleLoopPauseAsync();

        var state = await Settled(presenter, presenter.NextAsync());
        Assert.Equal(1, state.Index);
        Assert.False(state.SectionOn);
        Assert.True(state.LoopOn);
        Assert.Equal(1.5, state.LoopPauseSeconds);
        state = await Settled(presenter, presenter.PreviousAsync());
        Assert.False(state.SectionOn);
        Assert.True(state.LoopOn);
    }

    [Fact]
    public async Task ALateEndEventDuringTheNextPass_IsIgnored()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.SeekAsync(0.25);
        await presenter.ToggleSectionAsync();
        await presenter.SetSectionEndAsync(0.75);
        await presenter.ToggleLoopAsync();
        for (var i = 0; i < 3; i++)
            await presenter.CycleLoopPauseAsync();
        Assert.Equal(0, presenter.State.LoopPauseSeconds);
        await presenter.TogglePlaybackAsync();
        var seeks = player.Rates.Count;
        player.PlayTo(0.8);
        await WaitAsync(presenter, _ => player.IsPlaying && player.Rates.Count > seeks);

        // The clip's own Ended for the pass that just ended arrives while the repeat plays.
        var restarts = player.Rates.Count;
        player.RaiseEnded();
        await Task.Delay(150);
        var state = presenter.State;
        Assert.True(state.IsPlaying);
        Assert.False(state.IsWaitingToRepeat);
        Assert.True(player.IsPlaying);
        Assert.Equal(restarts, player.Rates.Count);
    }

    [Fact]
    public async Task SeeksWithASection_StayInsideIt()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, _, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleSectionAsync();
        await presenter.SetSectionStartAsync(0.4);
        await presenter.SetSectionEndAsync(0.6);

        var state = await presenter.SeekAsync(0.8);
        Assert.Equal(0.6, state.Position, 3);
        state = await presenter.SeekByAsync(-0.5);
        Assert.Equal(0.4, state.Position, 3);
    }

    [Fact]
    public async Task APlayerThatIgnoresTheRangeIsStoppedAtBAndThePlayheadStaysThere()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        player.StopsAtRangeEnd = false;
        await presenter.ToggleSectionAsync();
        await presenter.SetSectionEndAsync(0.5);
        await presenter.TogglePlaybackAsync();
        player.PlayTo(0.55);

        // Before: the tick read a stopped player as the clip end and jumped the playhead to 1.
        var state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.False(player.IsPlaying);
        Assert.Equal(0.5, state.Position, 3);
    }

    [Fact]
    public async Task AnInterruptionMidClip_PausesThereWithoutARepeat()
    {
        using var fixture = new NativeSliceFixture();
        var (presenter, player, _) = await OpenWithAudioAsync(fixture);
        using var _ = presenter;
        await presenter.ToggleLoopAsync();
        await presenter.TogglePlaybackAsync();
        player.PlayTo(0.4);
        await WaitAsync(presenter, s => s.Position >= 0.39);
        player.Interrupt();

        var state = await WaitAsync(presenter, s => !s.IsPlaying);
        Assert.False(state.IsWaitingToRepeat);
        Assert.Equal(0.4, state.Position, 3);
    }

    [Fact]
    public async Task Bars_AreTheClipsOwnOnceMeasuredAndThePlaceholderWhenNot()
    {
        using var fixture = new NativeSliceFixture();
        var measured = Enumerable.Range(0, NativeShadowingWaveform.BarCount).Select(i => i % 2 == 0 ? 1f : 0.2f).ToArray();
        var waveform = new ScratchClipWaveform { Bars = measured };
        var (presenter, _, state) = await OpenWithAudioAsync(fixture, waveform);
        using var _ = presenter;
        await presenter.WaveformTask;
        state = presenter.State;
        Assert.Equal(measured, state.WaveformBars.ToArray());

        waveform.Bars = null;
        state = await Settled(presenter, presenter.NextAsync());
        await presenter.WaveformTask;
        Assert.Equal(NativeShadowingWaveform.Bars.ToArray(), presenter.State.WaveformBars.ToArray());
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

    /// <summary>When true, a timed clip carries timings: the text's characters spread evenly over the 4 s clip.</summary>
    public bool Timed { get; set; }

    public async Task<NativeSpeechClip> GetAsync(
        string owner, string text, string language, CancellationToken cancellationToken)
    {
        Requests.Add((owner, text, language));
        if (Hang is { } hang)
            await hang.Task;
        return new NativeSpeechClip(Status,
            Status == NativeSpeechClipStatus.Ready ? [1, 2, 3] : null);
    }

    public async Task<NativeSpeechClip> GetTimedAsync(
        string owner, string text, string language, CancellationToken cancellationToken)
    {
        var clip = await GetAsync(owner, text, language, cancellationToken);
        if (!Timed || clip.Status != NativeSpeechClipStatus.Ready)
            return clip;
        var each = 4000.0 / text.Length;
        return clip with
        {
            Timings = [.. text.Select((c, i) => new SentenceStudio.Contracts.Speech.CharacterTimestamp
                { Char = c.ToString(), StartMs = i * each, EndMs = (i + 1) * each })]
        };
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
    public event Action? RangeEnded;
    /// <summary>False: a player that ignores the range end, so the presenter's tick must stop at B.</summary>
    public bool StopsAtRangeEnd { get; set; } = true;
    public double? RangeEnd { get; private set; }

    public void SetRangeEnd(double? endFraction) => RangeEnd = endFraction;

    /// <summary>Playback moves on to <paramref name="fraction"/>, stopping at the range end as a real player does.</summary>
    public void PlayTo(double fraction)
    {
        if (StopsAtRangeEnd && RangeEnd is { } end && fraction >= end)
        {
            _position = end * DurationSeconds;
            IsPlaying = false;
            RangeEnded?.Invoke();
            return;
        }
        _position = fraction * DurationSeconds;
    }

    /// <summary>A late end event, as a second notice for a pass that is over arrives.</summary>
    public void RaiseEnded() => Ended?.Invoke();

    /// <summary>Something outside the activity paused the audio (an interruption).</summary>
    public void Interrupt() => IsPlaying = false;

    public bool Load(byte[] audio)
    {
        RangeEnd = null;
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

internal sealed class ScratchClipWaveform : INativeClipWaveform
{
    public float[]? Bars { get; set; }

    public Task<float[]?> MeasureAsync(byte[] audio, int barCount, CancellationToken cancellationToken) =>
        Task.FromResult(Bars);
}
