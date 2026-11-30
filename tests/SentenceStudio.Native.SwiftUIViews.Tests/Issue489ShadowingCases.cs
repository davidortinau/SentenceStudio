using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

// Issue 489, Shadowing: a touch on the waveform moves the play head there. The real
// ShadowingScreen is opened on a real NativeShadowingPresenter over the scratch database
// (Issue356Scratch), whose resource is given a transcript so that no AI is asked. Only the
// voice is stood in for: the speech source returns three bytes and the player takes them as a
// four-second clip and records what it is told. The case touches the waveform's row of bars
// through the bridge, as the gesture reports a tap (InvokeTapFraction), paused and playing;
// Play after a touch near the end must go on from there, and a finished clip must still play
// again from the start; and the row is one adjustable control to VoiceOver, with a name, a
// value that follows the play head and adjustments that move it (InvokeAccessibilityAdjust).
static class Issue489ShadowingCases
{
    public static (string Name, Action Test)[] Cases() =>
    [
        ("Shadowing: a touch on the waveform moves the play head to that point, paused or playing (issue 489)", () => Opened((screen, presenter, player) =>
        {
            // Paused, as in the issue's picture: the play head moves and playback stays paused.
            Touch(screen, 0.5);
            Until(() => player.LastSeek == 0.5 && presenter.State.Position == 0.5,
                () => $"A touch at the middle of the waveform left the play head at {presenter.State.Position:0.###} of the clip (the player was last told to seek to {player.LastSeek:0.###}).");
            if (presenter.State.IsPlaying)
                throw new Exception("A touch on the waveform of a paused clip started playback.");
            var elapsed = Elapsed(screen);
            if (elapsed != "0:02.0")
                throw new Exception($"After a touch at the middle of a four-second clip the elapsed time reads {elapsed}, not 0:02.0.");

            // Play goes on from there, and a touch while playing moves the play head and keeps playing.
            Issue356Scratch.Wait(() => presenter.TogglePlaybackAsync());
            Issue356Scratch.Wait(() => presenter.AudioTask);
            if (!presenter.State.IsPlaying || player.LastSeek != 0.5)
                throw new Exception($"Play after the touch did not go on from the touched point: playing {presenter.State.IsPlaying}, last seek {player.LastSeek:0.###}.");
            Touch(screen, 0.25);
            Until(() => player.LastSeek == 0.25,
                () => $"A touch at a quarter of the waveform while playing left the player at {player.LastSeek:0.###}.");
            if (!presenter.State.IsPlaying)
                throw new Exception("A touch on the waveform while playing stopped playback.");
        })),
        ("Shadowing: Play after a touch near the end of the waveform goes on from there, and a finished clip plays again from the start (issue 489)", () => Opened((screen, presenter, player) =>
        {
            // 0.98 of four seconds is 3.92 s: inside the last tenth of a second, where Play
            // used to take the clip for finished and start it again.
            Touch(screen, 0.98);
            Until(() => player.LastSeek == 0.98 && presenter.State.Position == 0.98,
                () => $"A touch near the end of the waveform left the play head at {presenter.State.Position:0.###} of the clip.");
            Issue356Scratch.Wait(() => presenter.TogglePlaybackAsync());
            if (!presenter.State.IsPlaying || player.LastSeek != 0.98 || Math.Abs(player.PositionSeconds - 3.92) > 0.001)
                throw new Exception($"Play after a touch near the end did not go on from the touched point: playing {presenter.State.IsPlaying}, the player at {player.PositionSeconds:0.###} s, last told to seek to {player.LastSeek:0.###}.");
            var elapsed = Elapsed(screen);
            if (elapsed != "0:03.9")
                throw new Exception($"After Play from a touch at 0.98 of a four-second clip the elapsed time reads {elapsed}, not 0:03.9.");

            // The clip reaches its end by itself: Play then starts it again.
            player.Finish();
            Until(() => !presenter.State.IsPlaying && presenter.State.Position == 1,
                () => $"The clip ended and the screen still shows it playing ({presenter.State.IsPlaying}) at {presenter.State.Position:0.###}.");
            Issue356Scratch.Wait(() => presenter.TogglePlaybackAsync());
            if (!presenter.State.IsPlaying || player.LastSeek != 0 || player.PositionSeconds != 0)
                throw new Exception($"Play on a finished clip did not start it again: playing {presenter.State.IsPlaying}, the player at {player.PositionSeconds:0.###} s, last told to seek to {player.LastSeek:0.###}.");
            elapsed = Elapsed(screen);
            if (elapsed != "0:00.0")
                throw new Exception($"After Play on a finished clip the elapsed time reads {elapsed}, not 0:00.0.");
        })),
        ("Shadowing: to VoiceOver the waveform is one adjustable control with a name and the play head as its value, and adjusting it moves the play head (issue 489)", () => Opened((screen, presenter, player) =>
        {
            // The scratch host shows a text key as itself, so the name is the key of the
            // existing resource (NativeShadowing_PlaybackPosition, English and Korean).
            using var page = screen.Render(Look());
            var bars = Bars(page);
            if (bars.AccessibilityLabel != NativeShadowingText.Position)
                throw new Exception($"The waveform's row of bars has the accessible name \"{bars.AccessibilityLabel}\", not {NativeShadowingText.Position}.");
            if (bars.AccessibilityValue != "0:00.0 / 0:04.0")
                throw new Exception($"At the start of a four-second clip the waveform's accessible value is \"{bars.AccessibilityValue}\", not 0:00.0 / 0:04.0.");
            if (Find(page, NativeShadowingAccess.Elapsed) is null || Find(page, NativeShadowingAccess.Duration) is null)
                throw new Exception("The elapsed and total times are no longer drawn under the bars.");

            // VoiceOver's swipe up moves the play head on by a tenth of the clip, and the value
            // on the row on screen follows without a new render.
            try
            {
                bars.InvokeAccessibilityAdjust(increment: true);
            }
            catch (InvalidOperationException)
            {
                throw new Exception("The waveform's row of bars cannot be adjusted by VoiceOver.");
            }
            Until(() => Math.Abs(presenter.State.Position - 0.1) < 0.0001 && bars.AccessibilityValue == "0:00.4 / 0:04.0",
                () => $"An increment left the play head at {presenter.State.Position:0.###} of the clip and the accessible value at \"{bars.AccessibilityValue}\".");
            if (presenter.State.IsPlaying)
                throw new Exception("Adjusting the waveform of a paused clip started playback.");
            bars.InvokeAccessibilityAdjust(increment: true);
            Until(() => Math.Abs(presenter.State.Position - 0.2) < 0.0001 && bars.AccessibilityValue == "0:00.8 / 0:04.0",
                () => $"A second increment left the play head at {presenter.State.Position:0.###} and the accessible value at \"{bars.AccessibilityValue}\".");

            // Swipe down moves it back, and not past the start.
            bars.InvokeAccessibilityAdjust(increment: false);
            Until(() => Math.Abs(presenter.State.Position - 0.1) < 0.0001 && bars.AccessibilityValue == "0:00.4 / 0:04.0",
                () => $"A decrement left the play head at {presenter.State.Position:0.###} and the accessible value at \"{bars.AccessibilityValue}\".");
            bars.InvokeAccessibilityAdjust(increment: false);
            bars.InvokeAccessibilityAdjust(increment: false);
            Until(() => presenter.State.Position == 0 && player.LastSeek == 0 && bars.AccessibilityValue == "0:00.0 / 0:04.0",
                () => $"Decrements past the start left the play head at {presenter.State.Position:0.###} and the accessible value at \"{bars.AccessibilityValue}\".");

            // A touch keeps the value in step too.
            bars.InvokeTapFraction(0.5);
            Until(() => bars.AccessibilityValue == "0:02.0 / 0:04.0",
                () => $"After a touch at the middle the accessible value is \"{bars.AccessibilityValue}\", not 0:02.0 / 0:04.0.");

            // While the clip plays, the value follows the play head: the row drawn for the
            // playing state reads the player's position at each tick.
            Issue356Scratch.Wait(() => presenter.TogglePlaybackAsync());
            using var playing = screen.Render(Look());
            var playingBars = Bars(playing);
            player.PlayedTo(3);
            Until(() => playingBars.AccessibilityValue == "0:03.0 / 0:04.0",
                () => $"With the clip playing at 3 s the accessible value is \"{playingBars.AccessibilityValue}\", not 0:03.0 / 0:04.0.");
        })),
    ];

    // Opens the real screen on the real presenter over the scratch database, with the clip
    // prepared and paused at its start, and leaves the activity afterwards.
    private static void Opened(Action<ShadowingScreen, NativeShadowingPresenter, TouchedPlayer> body)
    {
        var player = new TouchedPlayer();
        using var scratch = Issue356Scratch.Open(padded: false, services =>
        {
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton<SkillProfileRepository>();
            services.AddSingleton<UserActivityRepository>();
            services.AddSingleton<ProgressCacheService>();
            services.AddSingleton<ILlmPlanGenerationService, NoLlmPlan>();
            services.AddSingleton<IProgressService, ProgressService>();
            services.AddSingleton<NativeActivityOwner>();
            services.AddSingleton<NativeActivityTimer>();
            services.AddSingleton<NativeShadowingContent>();
            services.AddSingleton<INativeShadowingSpeech, ThreeBytes>();
            services.AddSingleton<INativeShadowingPlayer>(player);
            services.AddSingleton<NativeShadowingPresenter>();
        }, (db, _) => db.LearningResources.Local.Single(resource => resource.Id == Issue356Scratch.ResourceId)
            .Transcript = "오늘은 날씨가 아주 좋아서 공원에 갔습니다. 저는 친구와 같이 점심을 맛있게 먹었습니다. "
                + "우리는 주말마다 도서관에서 한국어를 공부합니다. 어제는 비가 많이 와서 집에 있었습니다.");
        var launch = new NativeActivityLaunch(NativeActivityCatalog.Shadowing, Issue356Scratch.Owner,
            DateOnly.FromDateTime(DateTime.UtcNow), null, [Issue356Scratch.ResourceId], null,
            [], false, Issue356Scratch.ResourceId, PlanActivityType.Shadowing);
        using var screen = new ShadowingScreen(scratch.Host());
        Issue356Scratch.Wait(() => screen.OpenAsync(launch, CancellationToken.None));
        var presenter = scratch.Services.GetRequiredService<NativeShadowingPresenter>();
        Issue356Scratch.Wait(() => presenter.AudioTask);
        if (!presenter.State.ShowsWaveform)
            throw new Exception($"The screen shows no waveform to touch: phase {presenter.State.Phase}, audio issue {presenter.State.AudioIssue}.");
        body(screen, presenter, player);
        Issue356Scratch.Wait(() => screen.ExitAsync(CancellationToken.None));
    }

    // Renders the screen and reports a tap at this fraction of the width of the waveform's row
    // of bars (the waveform's first child), as SwiftUI's gesture would.
    private static void Touch(ShadowingScreen screen, double fraction)
    {
        using var page = screen.Render(Look());
        var bars = Bars(page);
        try
        {
            bars.InvokeTapFraction(fraction);
        }
        catch (InvalidOperationException)
        {
            throw new Exception("A touch on the waveform's bars does nothing: the row has no tap handler.");
        }
    }

    // The waveform's row of bars: its first child.
    private static SwiftView Bars(SwiftView page)
    {
        var waveform = Find(page, NativeShadowingAccess.Waveform)
            ?? throw new Exception($"No {NativeShadowingAccess.Waveform} in what the screen rendered.");
        var bars = waveform.Children[0];
        if (bars.Children.Count != NativeShadowingWaveform.BarCount)
            throw new Exception($"The waveform's first child holds {bars.Children.Count} views, not the {NativeShadowingWaveform.BarCount} bars.");
        return bars;
    }

    private static string Elapsed(ShadowingScreen screen)
    {
        using var page = screen.Render(Look());
        return (Find(page, NativeShadowingAccess.Elapsed)
            ?? throw new Exception($"No {NativeShadowingAccess.Elapsed} in what the screen rendered.")).Text;
    }

    private static SourceUiStyle Look() =>
        new(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 951);

    // The screen's command runs on from the tap by itself; the main run loop is turned while
    // waiting so that what it posts there (the in-place update of the bars) runs too.
    private static void Until(Func<bool> done, Func<string> otherwise)
    {
        for (var turn = 0; turn < 200 && !done(); turn++)
            NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.01));
        if (!done())
            throw new Exception(otherwise());
    }

    private static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

    private sealed class ThreeBytes : INativeShadowingSpeech
    {
        public Task<NativeSpeechClip> GetAsync(
            string owner, string text, string language, CancellationToken cancellationToken) =>
            Task.FromResult(new NativeSpeechClip(NativeSpeechClipStatus.Ready, [1, 2, 3]));
    }

    // A four-second clip that plays nothing and keeps the last seek it was given. The case moves
    // it on as playback would (PlayedTo) and ends it (Finish).
    private sealed class TouchedPlayer : INativeShadowingPlayer
    {
        public double LastSeek { get; private set; } = -1;
        public bool IsLoaded { get; private set; }
        public bool IsPlaying { get; private set; }
        public double DurationSeconds => IsLoaded ? 4 : 0;
        public double PositionSeconds { get; private set; }
        public event Action? Ended;

        public void PlayedTo(double seconds) => PositionSeconds = seconds;

        public void Finish()
        {
            PositionSeconds = DurationSeconds;
            IsPlaying = false;
            Ended?.Invoke();
        }

        public bool Load(byte[] audio)
        {
            IsPlaying = false;
            IsLoaded = audio.Length > 0;
            PositionSeconds = 0;
            return IsLoaded;
        }

        public bool Play(float rate) => IsPlaying = IsLoaded;

        public void Pause() => IsPlaying = false;

        public void Seek(double fraction)
        {
            LastSeek = fraction;
            PositionSeconds = fraction * DurationSeconds;
        }

        public void Stop()
        {
            IsPlaying = false;
            IsLoaded = false;
            PositionSeconds = 0;
        }

        public void Dispose() => Stop();
    }

    private sealed class NoLlmPlan : ILlmPlanGenerationService
    {
        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default) =>
            Task.FromResult<DailyPlanResponse?>(null);
    }
}
