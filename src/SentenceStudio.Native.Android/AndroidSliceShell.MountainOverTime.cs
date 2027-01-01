using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The mountain over time on Android: the shared <see cref="MountainPlayer"/> by the display's frames. It stops when
/// its page is left or covered, the app is no longer on screen or the window changes, so a foldable does too.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private readonly AndroidMountainFilm _mountainFilm = new();
    private readonly AndroidMountainGraph _mountainGraph = new();

    /// <summary>Moves when another week is shown, and with play, pause and the speed: what stands around the picture reads it.</summary>
    private readonly MutableState<int> _mountainWeeks = new(0);

    /// <summary>Moves with each frame in which new words grow in; only the drawing of those reads it.</summary>
    private readonly MutableState<int> _mountainFrames = new(0);

    private void ShowMountainView(string view) => UseMountain(browser =>
    {
        if (view != "time")
            browser.Show(view == "source" ? MountainView.BySource : MountainView.ByPractice);
        else if (MoreOwner() is { } owner)
            RunMoreOnUi(() => browser.ShowOverTimeAsync(owner));
    });

    private void RetryOverTime() => ShowMountainView("time");

    /// <summary>The mountain over time is what the learner looks at: nothing is over it or in its place.</summary>
    private bool IsOverTimeShown(MountainPlayer player) => _inForeground && _mountain is { IsOverTime: true } browser && ReferenceEquals(browser.Player, player)
        && _tab == ShellTab.Library && Destination == NativeDestination.Dashboard && !IsNewWordShown && !IsLevelsShown && !IsSortingShown && !IsSamPresented
        && (MorePage == MoreScreen.Mountain || IsLibrarySplit && MorePage == MoreScreen.None);

    private void StepOverTime(MountainPlayer player, Action<MountainPlayer> step)
    {
        step(player);
        _mountainWeeks.Value++;
        _mountainFrames.Value++;
    }

    private void PlayOverTime(MountainPlayer player)
    {
        if (player.IsPlaying)
        {
            StepOverTime(player, own => own.Pause());
            return;
        }
        StepOverTime(player, own => own.Play());
        RunMoreOnUi(async () =>
        {
            var window = (WindowWidthDp, WindowHeightDp, _fold);
            while (player.IsPlaying)
            {
                var now = await AndroidFrames.NextAsync(_lifetime.Token);
                if (!IsOverTimeShown(player) || window != (WindowWidthDp, WindowHeightDp, _fold))
                    player.Pause();
                var grown = player.Grown;
                if (player.Tick(now) || !player.IsPlaying)
                    _mountainWeeks.Value++;
                else if (player.Grown == grown)
                    continue;
                _mountainFrames.Value++;
            }
        });
    }

    /// <summary>The app is no longer on screen: its frames may not come any more.</summary>
    private void PauseOverTime()
    {
        if (_mountain?.Player is { IsPlaying: true } player)
            StepOverTime(player, own => own.Pause());
    }
}
