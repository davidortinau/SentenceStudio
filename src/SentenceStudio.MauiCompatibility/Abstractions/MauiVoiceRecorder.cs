#nullable enable
using Microsoft.Extensions.Logging;
using Plugin.Maui.Audio;

namespace SentenceStudio.Abstractions;

/// <summary>
/// Records with Plugin.Maui.Audio. The plugin records to a file, so that file lives in the app's cache
/// only while recording: what was said is then kept in memory and the file deleted.
/// </summary>
public sealed class MauiVoiceRecorder(IAudioPlayerFactory players, ILogger<MauiVoiceRecorder> logger) : IVoiceRecorder
{
    private IAudioRecorder? _recorder;
    private string? _file;
    private byte[]? _recording;
    private IUiAudioPlayer? _player;
    private int _session;

    public event Action? PlaybackEnded;

    public async Task<VoiceRecordingStart> StartAsync(CancellationToken cancellationToken = default)
    {
        var session = ++_session;
        StopPlayer();
        var allowed = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permissions.Microphone>);
        if (allowed is not (PermissionStatus.Granted or PermissionStatus.Limited))
            return VoiceRecordingStart.Denied;
        // The learner went on while the system was still asking.
        if (session != _session || cancellationToken.IsCancellationRequested)
            return VoiceRecordingStart.Failed;
        var recorder = AudioManager.Current.CreateRecorder();
        if (!recorder.CanRecordAudio)
            return VoiceRecordingStart.Failed;
        var file = Path.Combine(FileSystem.CacheDirectory, $"voice-{Guid.NewGuid():N}.wav");
        (_recorder, _file) = (recorder, file);
        try
        {
            await recorder.StartAsync(file);
        }
        catch
        {
            Forget(recorder);
            DeleteFile(file);
            throw;
        }
        if (session == _session)
            return VoiceRecordingStart.Started;
        // The learner went on while the microphone was opening, so nobody else will close it.
        Forget(recorder);
        try
        {
            await recorder.StopAsync();
        }
        finally
        {
            DeleteFile(file);
        }
        return VoiceRecordingStart.Failed;
    }

    private void Forget(IAudioRecorder recorder)
    {
        if (ReferenceEquals(recorder, _recorder))
            (_recorder, _file) = (null, null);
    }

    public async Task<bool> StopAsync()
    {
        if (_recorder is not { } recorder)
            return false;
        var file = _file;
        (_recorder, _file) = (null, null);
        try
        {
            using var said = new MemoryStream();
            var source = await recorder.StopAsync();
            await using (var stream = source.GetAudioStream())
                await stream.CopyToAsync(said);
            var recording = said.ToArray();
            // A microphone that gave nothing still leaves a file header, which would play forever.
            using var heard = recording.Length == 0 ? null : players.CreatePlayer(new MemoryStream(recording));
            if (heard is not { Duration: > 0 })
            {
                logger.LogWarning("The microphone gave no sound ({Bytes} bytes).", recording.Length);
                return false;
            }
            _recording = recording;
            return true;
        }
        finally
        {
            DeleteFile(file);
        }
    }

    public Task<bool> PlayAsync()
    {
        StopPlayer();
        if (_recording is not { } recording || players.CreatePlayer(new MemoryStream(recording)) is not { } player)
            return Task.FromResult(false);
        _player = player;
        player.PlaybackEnded += (_, _) =>
        {
            if (ReferenceEquals(player, _player))
                PlaybackEnded?.Invoke();
        };
        player.Play();
        return Task.FromResult(true);
    }

    public Task StopPlaybackAsync()
    {
        StopPlayer();
        return Task.CompletedTask;
    }

    public async Task DiscardAsync()
    {
        _session++;
        StopPlayer();
        var (recorder, file) = (_recorder, _file);
        (_recorder, _file) = (null, null);
        try
        {
            if (recorder is { IsRecording: true })
                await recorder.StopAsync();
        }
        finally
        {
            _recording = null;
            DeleteFile(file);
        }
    }

    private void StopPlayer()
    {
        var player = _player;
        _player = null;
        player?.Stop();
        player?.Dispose();
    }

    private void DeleteFile(string? file)
    {
        if (file is null)
            return;
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "A voice recording's temporary file could not be deleted.");
        }
    }
}
