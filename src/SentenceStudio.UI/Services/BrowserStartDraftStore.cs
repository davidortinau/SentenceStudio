using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The start's draft in the visitor's own browser, where it outlives the full page load of signing in. One for each
/// circuit. There is no browser while a page is prerendered: read it from <c>OnAfterRenderAsync</c>. A browser can refuse
/// its storage; then the draft lives as long as the page, and the start goes on.
/// </summary>
public sealed class BrowserStartDraftStore(IJSRuntime js, ILogger<BrowserStartDraftStore> logger) : IStartDraftStore
{
    private StartDraft? _kept;

    /// <summary>The browser's first language, known after the first read.</summary>
    public string? Language { get; private set; }

    public async Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using (var module = await js.InvokeAsync<IJSObjectReference>("import", cancellationToken, "./_content/SentenceStudio.UI/js/app.js"))
                Language = await module.InvokeAsync<string?>("browserLanguage", cancellationToken);
            return StartDraft.FromStored(await js.InvokeAsync<string?>("localStorage.getItem", cancellationToken, StartDraft.StorageKey)) ?? _kept;
        }
        catch (Exception ex) when (IsRefused(ex, cancellationToken))
        {
            logger.LogWarning(ex, "The start's draft could not be read from the browser.");
            return _kept;
        }
    }

    public async Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default)
    {
        _kept = draft;
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", cancellationToken, StartDraft.StorageKey, draft.ToStored());
        }
        catch (Exception ex) when (IsRefused(ex, cancellationToken))
        {
            logger.LogWarning(ex, "The start's draft could not be kept in the browser; it lasts as long as the page.");
        }
    }

    public async Task RemoveAsync(CancellationToken cancellationToken = default)
    {
        _kept = null;
        try
        {
            await js.InvokeVoidAsync("localStorage.removeItem", cancellationToken, StartDraft.StorageKey);
        }
        catch (Exception ex) when (IsRefused(ex, cancellationToken))
        {
            logger.LogWarning(ex, "The start's draft could not be removed from the browser.");
        }
    }

    private static bool IsRefused(Exception exception, CancellationToken cancellationToken) =>
        JsInteropFailure.IsExpected(exception) && !cancellationToken.IsCancellationRequested;
}
