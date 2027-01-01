namespace SentenceStudio.Native.Features.Vocabulary;

/// <summary>What Add Word saved, in the learner's words; <paramref name="Unconfirmed"/> when the server has not confirmed it yet.</summary>
internal sealed record NewWordSaved(string Message, bool Unconfirmed, IReadOnlyList<string> ResourceIds);

/// <summary>
/// The Library's Add Word: the new-word form over whatever page is open, with a browser of its own, so the
/// page under it keeps its place. One form at a time; a form that is still saving keeps its browser until
/// it has said what it saved, also when the next one is already open.
/// </summary>
internal sealed class NewWordForm<TBrowser>(Func<TBrowser> create) : IDisposable where TBrowser : VocabularyBrowser
{
    private readonly HashSet<TBrowser> _saving = [];
    private TBrowser? _browser;
    private bool _disposed;

    /// <summary>The browser whose form is open; null when it is not.</summary>
    internal TBrowser? Open => _browser is { IsFormOpen: true } browser ? browser : null;

    internal bool IsSaving => _saving.Count > 0;

    /// <returns>False when the owner was refused or the form was left before it was ready.</returns>
    internal async Task<bool> OpenAsync(string owner)
    {
        if (_disposed || Open is not null)
            return false;
        Release();
        var browser = create();
        _browser = browser;
        if (await browser.OpenForNewWordAsync(owner))
            return true;
        if (ReferenceEquals(_browser, browser) && !browser.IsFormOpen)
            Release();
        return false;
    }

    /// <returns>What was saved; null when it was not, and the form says why.</returns>
    internal async Task<NewWordSaved?> SaveAsync()
    {
        if (Open is not { } browser || !_saving.Add(browser))
            return null;
        try
        {
            var resources = browser.EditState.Draft?.ResourceIds ?? [];
            await browser.SaveAsync();
            if (_disposed || browser.IsFormOpen)
                return null;
            var list = browser.ListState;
            return list.Feedback is { } message ? new(message, list.FeedbackWarning, [.. resources]) : null;
        }
        finally
        {
            _saving.Remove(browser);
            if (!browser.IsFormOpen || !ReferenceEquals(_browser, browser))
                Drop(browser);
        }
    }

    /// <summary>
    /// Another page is wanted from under the form. An empty form closes; one with something in it stays and
    /// asks to add or discard it first.
    /// </summary>
    /// <returns>Whether the form is out of the way.</returns>
    internal bool TryLeave()
    {
        if (Open is not { } browser)
            return true;
        if (browser.IsNavigationBlocked)
            return false;
        if (browser.HasUnsavedEdits)
        {
            browser.ShowEditError(VocabularyBrowser.SaveBeforeOpeningAnotherKey);
            return false;
        }
        Release();
        return true;
    }

    /// <summary>Back, Cancel or Discard leaves without saving; not while it saves.</summary>
    internal void Close()
    {
        if (_browser is { IsNavigationBlocked: false })
            Release();
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var browser in _saving.ToArray())
            Drop(browser);
        Release();
    }

    private void Release()
    {
        var browser = _browser;
        _browser = null;
        // One that saves is dropped when it has finished.
        if (browser is not null && !_saving.Contains(browser))
            Drop(browser);
    }

    private void Drop(TBrowser browser)
    {
        if (ReferenceEquals(_browser, browser))
            _browser = null;
        browser.CloseWord();
        browser.Close();
        browser.Dispose();
    }
}
