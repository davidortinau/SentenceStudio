using System.Globalization;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// A list row's Delete (iOS swipe Delete, Android the row's menu): asks first, naming the
/// resource, then deletes it through the shared presenter's listed delete (same owner checks,
/// pending sync and list reload as the form's). Smart resources have none.
/// </summary>
internal sealed partial class AndroidResourcesCoordinator
{
    private string? _pendingListDelete;

    /// <summary>The row whose Delete is asking to confirm; null when none asks.</summary>
    internal string? PendingListDeleteId => _pendingListDelete;

    /// <summary>The row asking to be deleted is the one open in the form (beside the list).</summary>
    internal bool ListDeleteIsOpenForm =>
        IsFormOpen && !IsCreating && _pendingListDelete is { } id && _selectedId == id;

    /// <summary>The confirmation's message, with the resource's title; null when none asks.</summary>
    internal string? ListDeleteMessage
    {
        get
        {
            if (_pendingListDelete is not { } id)
                return null;
            var item = _presenter.List.Items.IsDefault ? null
                : _presenter.List.Items.FirstOrDefault(row => row.Id == id);
            var title = string.IsNullOrWhiteSpace(item?.Title)
                ? _text("NativeResources_Untitled") : item!.Title;
            return string.Format(CultureInfo.CurrentCulture,
                _text("Library_DeleteResourceConfirm"), title);
        }
    }

    /// <param name="besideForm">
    /// The list is drawn beside the open form (the Library split view), so its rows can be
    /// deleted while one is open; not while that form holds unsaved edits, which it says.
    /// </param>
    internal void RequestListDelete(string id, bool besideForm = false)
    {
        if (_disposed || IsNavigationBlocked || _pendingListDelete is not null)
            return;
        if (IsFormOpen)
        {
            if (!besideForm)
                return;
            if (FormHasUnsavedChanges)
            {
                _formErrorKey = "ResourceEdit_SaveBeforeOpeningAnother";
                Publish();
                return;
            }
        }
        var item = _presenter.List.Items.IsDefault ? null
            : _presenter.List.Items.FirstOrDefault(row => row.Id == id);
        if (item is null || item.IsSmartResource)
            return;
        _pendingListDelete = id;
        Publish();
    }

    internal void CancelListDelete()
    {
        if (_pendingListDelete is null)
            return;
        _pendingListDelete = null;
        Publish();
    }

    internal void ConfirmListDelete() => Run(ConfirmListDeleteAsync);

    private async Task ConfirmListDeleteAsync()
    {
        if (_pendingListDelete is not { } id)
            return;
        // The dialog goes at once; the presenter refuses a second delete while this runs.
        _pendingListDelete = null;
        Publish();
        var result = await _presenter.DeleteListedAsync(id, _lifetime.Token);
        if (_disposed)
            return;
        if (result == NativeResourceMutationResult.Success)
        {
            ListFeedback = _text("ResourceEdit_DeletedSuccess");
            if (IsFormOpen && _selectedId == id)
                CloseFormCore();
            // A delete whose reload failed still lists the row: read the list again.
            if (!_presenter.List.Items.IsDefault
                && _presenter.List.Items.Any(item => item.Id == id))
                await LoadListAsync();
        }
        else
            ListFeedback = NativeMyWordsText.Of(_text, NativeResourcePresenter.ListDeleteErrorKey(result),
                _presenter.List.Items.IsDefault ? null : _presenter.List.Items.FirstOrDefault(item => item.Id == id)?.Title);
        Publish();
    }
}
