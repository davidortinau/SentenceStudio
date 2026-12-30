using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Speech;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Reading;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.WebUI.Shared.DailyReview;

// What is heard and recorded on the page.
public sealed partial class DailyReviewActivity
{
    // ---- Sound: these run on the page's own dispatcher and never hold the gate ----

    private UiSpeechClipCache Clips => clips ??= new(StreamHistory, Files, Logger);

    /// <summary>The recording is to follow the example being played; a stop, another sound or the next step ends that.</summary>
    private bool mineFollows;

    /// <summary>The example and then the learner's own recording, or stops them.</summary>
    private async Task PlayBothAsync()
    {
        if (sound != Sound.None)
        {
            await StopSoundAsync();
            return;
        }
        if (hasRecording)
            await HearAsync(thenMine: true);
    }

    private Task HearAsync() => HearAsync(thenMine: false);

    /// <summary>Plays what is on screen in the language being learned, exactly as it is shown, or stops it.</summary>
    private async Task HearAsync(bool thenMine)
    {
        if (Audible is not { } phrase || isRecording || isAskingForMicrophone || Step is not { } step || !CanAct(step.Id))
            return;
        var playing = sound is Sound.Example or Sound.Loading;
        await StopSoundAsync();
        if (playing || leaving)
            return;
        var request = soundRequest;
        var mine = playback = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        sound = Sound.Loading;
        mineFollows = thenMine;
        noticeKey = null;
        StateHasChanged();
        try
        {
#pragma warning disable CS0618 // The quiz's plain clip, so a word heard there is not made again; the timestamped call has another cache.
            var clip = await Clips.GetOrCreateAsync(phrase, Voices.GetVoiceForLanguage(Language), Connectivity.IsInternetAvailable, "word",
                (voice, token) => Speech.TextToSpeechAsync(phrase, voice, 0.5f, 0.75f, 0.85f, cancellationToken: token), lifetime.Token);
#pragma warning restore CS0618
            if (request != soundRequest)
                return;
            if (clip.Audio is not { } audio)
            {
                EndSound(request, clip.Status == UiSpeechClipStatus.Offline ? "DailyReview_AudioOffline" : "DailyReview_AudioFailed");
                return;
            }
            if (AudioPlayers.CanPlayLocally)
            {
                var player = nativeAudio.CreatePlayer(AudioPlayers, new MemoryStream(audio));
                player.PlaybackEnded += (_, _) => InvokeAsync(() => EndSound(request)).Observe(ex => Logger.LogWarning(ex, "The end of a clip was not taken up."));
                player.Play();
            }
            else
            {
                browserAudioAttempted = true;
                await BrowserAudioPlayback.PlayAndTrackAsync(JS, audio, self ??= DotNetObjectReference.Create(this), mine.Token, Logger);
            }
            if (request == soundRequest)
                sound = Sound.Example;
        }
        catch (Exception ex) when (request != soundRequest || leaving)
        {
            // Another sound, a recording or the next step came first.
            Logger.LogDebug("A superseded clip ended: {Failure}.", ex.GetType().Name);
        }
        catch (Exception ex)
        {
            // The phrase is learner content; only the failure type is logged.
            Logger.LogError("Daily Review audio could not be played: {Failure}.", ex.GetType().Name);
            EndSound(request, "DailyReview_AudioFailed");
        }
    }

    private async Task PlayMineAsync()
    {
        if (!hasRecording || isRecording || isAskingForMicrophone || isEndingRecording || !CanAct(null))
            return;
        var request = soundRequest;
        var plays = false;
        try
        {
            sound = Sound.Mine;
            plays = await Voice.PlayAsync();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "A recording could not be played.");
        }
        if (!plays)
            EndSound(request, "DailyReview_AudioFailed");
        StateHasChanged();
    }

    private void EndSound(int request, string? failedKey = null)
    {
        if (request != soundRequest || leaving)
            return;
        var follows = mineFollows && sound != Sound.Mine;
        (sound, mineFollows) = (Sound.None, false);
        noticeKey = failedKey ?? noticeKey;
        StateHasChanged();
        // Without the example the learner still hears their own.
        if (follows)
            PlayMineAsync().Observe(ex => Logger.LogError(ex, "A recording did not follow the example."));
    }

    private void OnMineEnded() => InvokeAsync(() =>
    {
        if (sound == Sound.Mine)
            EndSound(soundRequest);
    }).Observe(ex => Logger.LogWarning(ex, "The end of a recording was not taken up."));

    [JSInvokable]
    public void OnJsTimeUpdate(double seconds)
    {
    }

    [JSInvokable]
    public void OnJsPlaybackEnded()
    {
        if (sound is Sound.Example or Sound.Loading)
            EndSound(soundRequest);
    }

    private async Task StopSoundAsync()
    {
        soundRequest++;
        var was = sound;
        (sound, mineFollows) = (Sound.None, false);
        if (Interlocked.Exchange(ref playback, null) is { } playing)
        {
            await playing.CancelAsync();
            playing.Dispose();
        }
        try
        {
            nativeAudio.Stop();
            if (was == Sound.Mine)
                await Voice.StopPlaybackAsync();
            if (browserAudioAttempted)
            {
                browserAudioAttempted = false;
                await JS.InvokeVoidAsync("audioInterop.stop");
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Daily Review audio could not be stopped.");
        }
    }

    // ---- Recording: held by the recorder in memory on the learner's device until the next step ----

    private async Task RecordAsync()
    {
        if (isAskingForMicrophone || isEndingRecording || Step is not { Kind: DailyReviewStepKind.Say } step || !CanAct(step.Id))
            return;
        if (isRecording)
        {
            await StopRecordingAsync();
            return;
        }
        isAskingForMicrophone = true;
        noticeKey = null;
        await StopSoundAsync();
        StateHasChanged();
        var started = VoiceRecordingStart.Failed;
        try
        {
            started = await Voice.StartAsync(lifetime.Token);
        }
        catch (Exception ex)
        {
            if (!leaving)
                Logger.LogError(ex, "Daily Review could not record.");
        }
        isAskingForMicrophone = false;
        if (leaving || Step?.Id != step.Id)
        {
            await DiscardRecordingAsync();
            return;
        }
        if (started != VoiceRecordingStart.Started)
        {
            noticeKey = started == VoiceRecordingStart.Denied ? "DailyReview_MicDenied" : "DailyReview_RecordFailed";
            return;
        }
        isRecording = true;
        recordingLimit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        EndLongRecordingAsync(recordingLimit.Token).Observe(ex => Logger.LogError(ex, "A long recording was not ended."));
    }

    private async Task EndLongRecordingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LongestRecording, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await StopRecordingAsync();
        StateHasChanged();
    }

    private async Task StopRecordingAsync()
    {
        if (!isRecording)
            return;
        isRecording = false;
        // Until the recorder has let go, another recording would take this one's place.
        isEndingRecording = true;
        EndRecordingLimit();
        var step = Step?.Id;
        try
        {
            var kept = await Voice.StopAsync();
            if (Step?.Id != step)
                return;
            hasRecording |= kept;
            if (!kept)
                noticeKey = "DailyReview_RecordFailed";
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "A recording could not be kept.");
            noticeKey = "DailyReview_RecordFailed";
        }
        finally
        {
            isEndingRecording = false;
        }
    }

    private async Task DiscardRecordingAsync()
    {
        EndRecordingLimit();
        (isRecording, hasRecording) = (false, false);
        try
        {
            await Voice.DiscardAsync();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "A recording could not be dropped.");
        }
    }

    private void EndRecordingLimit()
    {
        recordingLimit?.Cancel();
        recordingLimit?.Dispose();
        recordingLimit = null;
    }
}
