using AVFoundation;
using Foundation;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// Non-UI AVAudioPlayer for one Shadowing clip. Slow/Normal is the player's
/// time-stretched rate (pitch preserved), because the synthesize API returns
/// one normal-speed clip per phrase and voice. With a range end set, a 10 ms
/// timer watches CurrentTime, fades the last 15 ms so the cut does not click,
/// pauses at the end and raises RangeEnded.
/// </summary>
public sealed class NativeShadowingPlayer : INativeShadowingPlayer
{
    private readonly object _gate = new();
    private AVAudioPlayer? _player;
    private NSData? _data;
    private EventHandler<AVStatusEventArgs>? _finished;
    private double? _rangeEnd;
    private Timer? _rangeTimer;
    private bool _fading;

    private const double FadeSeconds = 0.015;
    private static readonly TimeSpan RangePoll = TimeSpan.FromMilliseconds(10);

    public event Action? Ended;

    public event Action? RangeEnded;

    public void SetRangeEnd(double? endFraction)
    {
        lock (_gate)
        {
            _rangeEnd = endFraction is { } end && double.IsFinite(end) ? Math.Clamp(end, 0, 1) : null;
            // A fade toward the old end must not carry on past it: the next check fades again
            // if the new end is as close.
            if (_player is { } player)
                RestoreVolumeCore(player);
            UpdateRangeTimerCore();
        }
    }

    private void UpdateRangeTimerCore()
    {
        var watch = _rangeEnd is not null && _player?.Playing == true;
        if (watch && _rangeTimer is null)
            _rangeTimer = new Timer(_ => CheckRange(), null, RangePoll, RangePoll);
        else if (!watch && _rangeTimer is not null)
        {
            _rangeTimer.Dispose();
            _rangeTimer = null;
        }
    }

    private void CheckRange()
    {
        var ended = false;
        lock (_gate)
        {
            if (_player is not { } player || _rangeEnd is not { } end || !player.Playing || player.Duration <= 0)
                return;
            var endSeconds = end * player.Duration;
            var current = player.CurrentTime;
            if (current >= endSeconds)
            {
                player.Pause();
                player.CurrentTime = endSeconds;
                RestoreVolumeCore(player);
                UpdateRangeTimerCore();
                ended = true;
            }
            else if (!_fading && current >= endSeconds - FadeSeconds * Math.Max(player.Rate, 0.5f))
            {
                _fading = true;
                player.SetVolume(0, FadeSeconds);
            }
        }
        if (ended)
            RangeEnded?.Invoke();
    }

    private void RestoreVolumeCore(AVAudioPlayer player)
    {
        if (!_fading)
            return;
        _fading = false;
        player.Volume = 1;
    }

    public bool IsLoaded
    {
        get { lock (_gate) return _player is not null; }
    }

    public bool IsPlaying
    {
        get { lock (_gate) return _player?.Playing == true; }
    }

    public double DurationSeconds
    {
        get { lock (_gate) return _player is { } p && double.IsFinite(p.Duration) ? p.Duration : 0; }
    }

    public double PositionSeconds
    {
        get { lock (_gate) return _player is { } p && double.IsFinite(p.CurrentTime) ? p.CurrentTime : 0; }
    }

    public bool Load(byte[] audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        lock (_gate)
        {
            ReleaseCore();
            if (audio.Length == 0)
                return false;
            _data = NSData.FromArray(audio);
            var player = AVAudioPlayer.FromData(_data, out var error);
            if (player is null || error is not null)
            {
                player?.Dispose();
                ReleaseCore();
                return false;
            }
            player.EnableRate = true;
            if (!player.PrepareToPlay())
            {
                player.Dispose();
                ReleaseCore();
                return false;
            }
            _finished = (_, _) => Ended?.Invoke();
            player.FinishedPlaying += _finished;
            _player = player;
            return true;
        }
    }

    public bool Play(float rate)
    {
        lock (_gate)
        {
            if (_player is not { } player)
                return false;
            player.Rate = Math.Clamp(rate, 0.5f, 2f);
            RestoreVolumeCore(player);
            var playing = player.Play();
            UpdateRangeTimerCore();
            return playing;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_player is not { } player)
                return;
            player.Pause();
            RestoreVolumeCore(player);
            UpdateRangeTimerCore();
        }
    }

    public void Seek(double fraction)
    {
        lock (_gate)
        {
            if (_player is { } player && double.IsFinite(fraction) && player.Duration > 0)
            {
                player.CurrentTime = Math.Clamp(fraction, 0, 1) * player.Duration;
                RestoreVolumeCore(player);
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
            ReleaseCore();
    }

    private void ReleaseCore()
    {
        _rangeTimer?.Dispose();
        _rangeTimer = null;
        _rangeEnd = null;
        _fading = false;
        var (player, data) = (_player, _data);
        (_player, _data) = (null, null);
        if (player is not null)
        {
            if (_finished is not null)
                player.FinishedPlaying -= _finished;
            AudioPlayerRelease.StopAndRelease(player, data);
        }
        else
            data?.Dispose();
        _finished = null;
    }

    public void Dispose() => Stop();
}
