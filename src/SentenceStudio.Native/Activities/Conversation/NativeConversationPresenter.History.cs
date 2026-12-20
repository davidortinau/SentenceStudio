using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// Saved conversations: each message is saved through the owner's <see cref="IConversationStore"/>
/// as it is sent or received (a grade saves its message again), and the earlier conversations in
/// the chat's language can be continued or deleted. The device store queues every change for the
/// server, so the web, MAUI and the learner's other devices hold the same history.
/// </summary>
public sealed partial class NativeConversationPresenter
{
    // The chat on screen, saved as it happens; null until its opening line or first message.
    private ConversationTranscript? _transcript;
    private NativeConversationHistory? _history;
    // Spoken turns completed since the voice pump last saved.
    private readonly List<ConversationChunk> _spokenToSave = [];

    /// <summary>Opens the earlier conversations sheet and reads them from the store.</summary>
    public async Task<NativeConversationState> OpenHistoryAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (!State.CanOpenHistory)
                return State;
            _history = new(true, []);
            PublishCurrent();
            _history = await LoadHistoryAsync();
            return PublishCurrent();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NativeConversationState> CloseHistoryAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            _history = null;
            return PublishCurrent();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Continues an earlier conversation: its messages, scenario and language come back and the
    /// next message is added to it. A reply or opening still on its way belongs to the chat left.
    /// </summary>
    public async Task<NativeConversationState> ResumeAsync(string conversationId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_history is null || string.IsNullOrWhiteSpace(conversationId))
                return State;
            Conversation? stored;
            try
            {
                using var scope = scopes.CreateScope();
                stored = await Store(scope).GetConversationAsync(conversationId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Conversation could not read an earlier conversation.");
                stored = null;
            }
            if (!Active())
                return Refuse();
            if (stored is null)
            {
                _history = _history with { ErrorKey = NativeConversationText.ResumeFailed };
                return PublishCurrent();
            }
            _generation++;
            StopVoiceCore();
            StopAudioCore();
            ForgetVoiceTurns();
            _chunks.Clear();
            _chunks.AddRange((stored.Chunks ?? []).OrderBy(chunk => chunk.SentTime));
            _transcript = ConversationTranscript.Resume(stored);
            _active = _scenarios.FirstOrDefault(scenario => scenario.Id == stored.ScenarioId);
            if (NativeConversationState.Languages.Contains(stored.Language))
                _language = stored.Language;
            _waiting = false;
            _starting = false;
            _showPhrases = false;
            _notices = [];
            _history = null;
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Deletes an earlier conversation and its messages here and, through sync, everywhere.
    /// Deleting the conversation on screen starts a new chat.
    /// </summary>
    public async Task<NativeConversationState> DeleteHistoryAsync(string conversationId,
        CancellationToken cancellationToken = default)
    {
        OpeningRequest? opening = null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_history is null || string.IsNullOrWhiteSpace(conversationId))
                return State;
            bool deleted;
            try
            {
                using var scope = scopes.CreateScope();
                deleted = await Store(scope).DeleteConversationAsync(conversationId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Conversation could not delete an earlier conversation.");
                deleted = false;
            }
            if (!Active())
                return Refuse();
            if (!deleted)
            {
                _history = _history with { ErrorKey = NativeConversationText.DeleteFailed };
                return PublishCurrent();
            }
            _history = _history with
            {
                Items = [.. _history.Items.Where(item => item.Id != conversationId)],
                ErrorKey = null,
            };
            if (_transcript?.ConversationId == conversationId)
            {
                _history = null;
                opening = BeginOpeningLocked();
            }
            PublishCurrent();
        }
        finally
        {
            _gate.Release();
        }
        return opening is null ? State : await CompleteOpeningAsync(opening);
    }

    /// <summary>The owner's conversations in the chat's language, most recently used first. Caller holds the gate.</summary>
    private async Task<NativeConversationHistory?> LoadHistoryAsync()
    {
        try
        {
            using var scope = scopes.CreateScope();
            var summaries = ConversationHistory.Summaries(await Store(scope).GetAllConversationsAsync(), _language);
            return new(false, [.. summaries.Select(summary => new NativeConversationHistoryItem(
                summary.Id,
                _scenarios.FirstOrDefault(scenario => scenario.Id == summary.ScenarioId)?.DisplayName,
                summary.LastMessageAt,
                summary.MessageCount,
                summary.Preview,
                summary.Id == _transcript?.ConversationId))]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Conversation could not read the earlier conversations.");
            _notices = [new(NativeMessageKind.Error, NativeConversationText.HistoryLoadFailed)];
            return null;
        }
    }

    /// <summary>The transcript the next message belongs to, started when the opening line failed. Caller holds the gate.</summary>
    private ConversationTranscript CurrentTranscript() =>
        _transcript ??= new ConversationTranscript(_language, _active?.Id);

    /// <summary>
    /// Saves new or newly graded messages. False when any is still unsaved: it stays on screen and
    /// queued in the transcript, and is saved again with the next message. Caller holds the gate.
    /// </summary>
    private async Task<bool> SaveMessagesAsync(ConversationTranscript transcript, params ConversationChunk[] messages)
    {
        if (_launch is null || !owner.IsActive(_launch.UserId))
            return false;
        try
        {
            using var scope = scopes.CreateScope();
            if (await transcript.SaveAsync(Store(scope), messages))
                return true;
            logger.LogWarning("Conversation messages were not saved; they stay queued for the next save.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Conversation could not save its messages.");
        }
        return false;
    }

    /// <summary>
    /// Saves the spoken turns that have words and are not saved yet: the completed ones the voice
    /// pump collected, or, when voice ends, every turn left (a partner turn cut off mid-sentence
    /// keeps what was heard). Caller holds the gate.
    /// </summary>
    private async Task<bool> SaveSpokenTurnsAsync(bool all)
    {
        var turns = all
            ? _chunks.Where(chunk => _voiceChunks.Contains(chunk)).ToList()
            : [.. _spokenToSave];
        _spokenToSave.Clear();
        var transcript = CurrentTranscript();
        turns = [.. turns.Where(turn => _chunks.Contains(turn) && HasWords(turn) && !transcript.IsMessageSaved(turn))];
        return turns.Count == 0 || await SaveMessagesAsync(transcript, [.. turns]);
    }

    private static bool HasWords(ConversationChunk chunk) =>
        !string.IsNullOrWhiteSpace(chunk.Text) && chunk.Text != Untranscribed;

    private static IConversationStore Store(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IConversationStore>();

    private void AddNotice(string key) =>
        _notices = _notices.Any(notice => notice.Key == key)
            ? _notices
            : _notices.Add(new(NativeMessageKind.Error, key));
}
