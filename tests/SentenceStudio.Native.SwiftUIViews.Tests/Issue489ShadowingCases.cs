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
// through the bridge, as the gesture reports a tap (InvokeTapFraction), paused and playing.
static class Issue489ShadowingCases
{
    public static (string Name, Action Test)[] Cases() =>
    [
        ("Shadowing: a touch on the waveform moves the play head to that point, paused or playing (issue 489)", () =>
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
            Issue356Scratch.Wait(() => screen.ExitAsync(CancellationToken.None));
        }),
    ];

    // Renders the screen and reports a tap at this fraction of the width of the waveform's row
    // of bars (the waveform's first child), as SwiftUI's gesture would.
    private static void Touch(ShadowingScreen screen, double fraction)
    {
        using var page = screen.Render(Look());
        var waveform = Find(page, NativeShadowingAccess.Waveform)
            ?? throw new Exception($"No {NativeShadowingAccess.Waveform} in what the screen rendered.");
        var bars = waveform.Children[0];
        if (bars.Children.Count != NativeShadowingWaveform.BarCount)
            throw new Exception($"The waveform's first child holds {bars.Children.Count} views, not the {NativeShadowingWaveform.BarCount} bars.");
        try
        {
            bars.InvokeTapFraction(fraction);
        }
        catch (InvalidOperationException)
        {
            throw new Exception("A touch on the waveform's bars does nothing: the row has no tap handler.");
        }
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

    // A four-second clip that plays nothing and keeps the last seek it was given.
    private sealed class TouchedPlayer : INativeShadowingPlayer
    {
        public double LastSeek { get; private set; } = -1;
        public bool IsLoaded { get; private set; }
        public bool IsPlaying { get; private set; }
        public double DurationSeconds => IsLoaded ? 4 : 0;
        public double PositionSeconds { get; private set; }
#pragma warning disable CS0067 // The clip never ends by itself here.
        public event Action? Ended;
#pragma warning restore CS0067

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
