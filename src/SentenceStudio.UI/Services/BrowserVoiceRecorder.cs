using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// Records with the browser's MediaRecorder (wwwroot/js/voice-recorder.js). The recording stays in the
/// page: only "recorded" and "ended" reach the server.
/// </summary>
public sealed class BrowserVoiceRecorder(IJSRuntime js, ILogger<BrowserVoiceRecorder> logger) : IVoiceRecorder
{
    internal const string ModulePath = "./_content/SentenceStudio.UI/js/voice-recorder.js";

    private IJSObjectReference? _module;
    private DotNetObjectReference<Callbacks>? _callbacks;

    public event Action? PlaybackEnded;

    public async Task<VoiceRecordingStart> StartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var module = _module ??= await js.InvokeAsync<IJSObjectReference>("import", cancellationToken, ModulePath);
            // The token takes the place of the interop's one-minute limit: the browser's question can wait longer.
            return await module.InvokeAsync<string>("start", cancellationToken) switch
            {
                "started" => VoiceRecordingStart.Started,
                "denied" => VoiceRecordingStart.Denied,
                _ => VoiceRecordingStart.Failed,
            };
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "The browser could not start a recording.");
            return VoiceRecordingStart.Failed;
        }
    }

    public async Task<bool> StopAsync()
    {
        try
        {
            return _module is not null && await _module.InvokeAsync<bool>("stop");
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "The browser could not end a recording.");
            return false;
        }
    }

    public async Task<bool> PlayAsync()
    {
        if (_module is null)
            return false;
        _callbacks ??= DotNetObjectReference.Create(new Callbacks(() => PlaybackEnded?.Invoke()));
        try
        {
            return await _module.InvokeAsync<bool>("play", _callbacks);
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "The browser could not play a recording.");
            return false;
        }
    }

    public async Task StopPlaybackAsync()
    {
        try
        {
            if (_module is not null)
                await _module.InvokeVoidAsync("stopPlayback");
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            logger.LogDebug("The browser recorder was already gone: {Failure}.", ex.GetType().Name);
        }
    }

    public async Task DiscardAsync()
    {
        var module = _module;
        var callbacks = _callbacks;
        (_module, _callbacks) = (null, null);
        try
        {
            if (module is null)
                return;
            await module.InvokeVoidAsync("discard");
            await module.DisposeAsync();
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            // The page is gone, and the recording with it.
            logger.LogDebug("The browser recorder was already gone: {Failure}.", ex.GetType().Name);
        }
        finally
        {
            callbacks?.Dispose();
        }
    }

    /// <summary>What the script calls; public so the interop can reach it.</summary>
    public sealed class Callbacks(Action ended)
    {
        [JSInvokable]
        public void OnEnded() => ended();
    }
}
