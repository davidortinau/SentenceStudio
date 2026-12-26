using Android.Media;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Non-UI MediaPlayer for one Shadowing clip. The clip is written to a
/// private cache file (MediaPlayer cannot read a byte array) that is deleted
/// on Stop. Slow/Normal is PlaybackParams speed with pitch preserved. With a
/// range end set, a 10 ms timer watches CurrentPosition, pauses at the end and
/// raises RangeEnded.
/// </summary>
internal sealed class AndroidShadowingPlayer(string cacheDirectory) : INativeShadowingPlayer
{
    private readonly object _gate = new();
    private MediaPlayer? _player;
    private string? _file;
    private bool _playing;
    private double? _rangeEnd;
    private Timer? _rangeTimer;
    // MediaPlayer.SeekTo is asynchronous: until SeekComplete, CurrentPosition can still report
    // the old spot (at B after a repeat's seek to A), so the range watch waits.
    private bool _seeking;

    private static readonly TimeSpan RangePoll = TimeSpan.FromMilliseconds(10);

    public event Action? Ended;

    public event Action? RangeEnded;

    public void SetRangeEnd(double? endFraction)
    {
        lock (_gate)
        {
            _rangeEnd = endFraction is { } end && double.IsFinite(end) ? Math.Clamp(end, 0, 1) : null;
            UpdateRangeTimerCore();
        }
    }

    private void UpdateRangeTimerCore()
    {
        var watch = _rangeEnd is not null && _player is not null && _playing;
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
            if (_player is not { } player || _rangeEnd is not { } end || !_playing || _seeking
                || player.Duration <= 0)
                return;
            try
            {
                var endMs = (int)(end * player.Duration);
                if (player.CurrentPosition >= endMs)
                {
                    player.Pause();
                    _playing = false;
                    UpdateRangeTimerCore();
                    ended = true;
                }
            }
            catch (Java.Lang.IllegalStateException)
            {
                return;
            }
        }
        if (ended)
            RangeEnded?.Invoke();
    }

    public bool IsLoaded { get { lock (_gate) return _player is not null; } }

    public bool IsPlaying { get { lock (_gate) return _player is not null && _playing; } }

    public double DurationSeconds
    {
        get { lock (_gate) return _player is { } p ? Math.Max(0, p.Duration) / 1000.0 : 0; }
    }

    public double PositionSeconds
    {
        get { lock (_gate) return _player is { } p ? Math.Max(0, p.CurrentPosition) / 1000.0 : 0; }
    }

    public bool Load(byte[] audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        lock (_gate)
        {
            ReleaseCore();
            if (audio.Length == 0)
                return false;
            try
            {
                Directory.CreateDirectory(cacheDirectory);
                _file = Path.Combine(cacheDirectory, $"shadow_play_{Guid.NewGuid():N}.mp3");
                File.WriteAllBytes(_file, audio);
                var player = new MediaPlayer();
                player.SetDataSource(_file);
                player.Prepare();
                player.Completion += OnCompletion;
                player.SeekComplete += OnSeekComplete;
                _player = player;
                return true;
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException
                or UnauthorizedAccessException)
            {
                ReleaseCore();
                return false;
            }
        }
    }

    private void OnSeekComplete(object? sender, EventArgs e)
    {
        lock (_gate)
            _seeking = false;
    }

    private void OnCompletion(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            _playing = false;
            UpdateRangeTimerCore();
        }
        Ended?.Invoke();
    }

    public bool Play(float rate)
    {
        lock (_gate)
        {
            if (_player is not { } player)
                return false;
            try
            {
                player.PlaybackParams = new PlaybackParams()
                    .SetSpeed(Math.Clamp(rate, 0.5f, 2f))
                    .SetPitch(1f);
                // Setting PlaybackParams on a prepared player starts it.
                if (!player.IsPlaying)
                    player.Start();
                _playing = true;
                UpdateRangeTimerCore();
                return true;
            }
            catch (Java.Lang.Exception)
            {
                _playing = false;
                return false;
            }
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_player is { } player && player.IsPlaying)
                player.Pause();
            _playing = false;
            UpdateRangeTimerCore();
        }
    }

    public void Seek(double fraction)
    {
        lock (_gate)
        {
            if (_player is { } player && double.IsFinite(fraction) && player.Duration > 0)
            {
                _seeking = true;
                player.SeekTo((int)(Math.Clamp(fraction, 0, 1) * player.Duration));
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
        _playing = false;
        _seeking = false;
        _rangeTimer?.Dispose();
        _rangeTimer = null;
        _rangeEnd = null;
        if (_player is { } player)
        {
            player.Completion -= OnCompletion;
            player.SeekComplete -= OnSeekComplete;
            try { player.Stop(); } catch (Java.Lang.IllegalStateException) { }
            player.Release();
            player.Dispose();
        }
        _player = null;
        if (_file is { } file)
        {
            // Task-owned temporary playback copy; the cached clip stays in AudioCache.
            try { File.Delete(file); } catch (IOException) { }
        }
        _file = null;
    }

    public void Dispose() => Stop();
}
