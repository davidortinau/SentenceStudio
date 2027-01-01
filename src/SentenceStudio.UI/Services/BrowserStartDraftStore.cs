using Microsoft.JSInterop;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The start's draft in the visitor's own browser, where it outlives the full page load of signing in. One for each
/// circuit. There is no browser while a page is prerendered: read it from <c>OnAfterRenderAsync</c>.
/// </summary>
public sealed class BrowserStartDraftStore(IJSRuntime js) : IStartDraftStore
{
    /// <summary>The browser's first language, known after the first read.</summary>
    public string? Language { get; private set; }

    public async Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default)
    {
        await using (var module = await js.InvokeAsync<IJSObjectReference>("import", cancellationToken, "./_content/SentenceStudio.UI/js/app.js"))
            Language = await module.InvokeAsync<string?>("browserLanguage", cancellationToken);
        return StartDraft.FromStored(await js.InvokeAsync<string?>("localStorage.getItem", cancellationToken, StartDraft.StorageKey));
    }

    public async Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default) =>
        await js.InvokeVoidAsync("localStorage.setItem", cancellationToken, StartDraft.StorageKey, draft.ToStored());

    public async Task RemoveAsync(CancellationToken cancellationToken = default) =>
        await js.InvokeVoidAsync("localStorage.removeItem", cancellationToken, StartDraft.StorageKey);
}
