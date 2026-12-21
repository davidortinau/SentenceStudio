using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// The conversation a learner is having, saved through <see cref="IConversationStore"/> as it
/// happens, for every client (the shared Razor page on the web and MAUI, the native presenter).
/// The store resolves the owner itself; this class never names one.
/// </summary>
/// <remarks>
/// The conversation row is made with the learner's first message, so opening the page and leaving
/// leaves no one-line conversation in the history; the persona's opening line is held until then
/// and saved first. A message or a grade that fails to save stays queued here, in order, and is
/// saved again with the next save: the in-memory transcript is never what a failure changes.
/// Saves are serialized, so two callers never make the conversation twice or write out of order.
/// </remarks>
public sealed class ConversationTranscript
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<ConversationChunk> _queued = [];
    private readonly HashSet<string> _saved = new(StringComparer.Ordinal);
    private readonly Conversation _conversation;
    private bool _conversationSaved;
    private bool _started;

    public ConversationTranscript(string language, string? scenarioId)
    {
        _conversation = new Conversation
        {
            Language = string.IsNullOrWhiteSpace(language) ? "Korean" : language,
            ScenarioId = scenarioId,
            CreatedAt = DateTime.UtcNow,
        };
    }

    private ConversationTranscript(Conversation stored)
    {
        _conversation = new Conversation
        {
            Id = stored.Id,
            Language = stored.Language,
            ScenarioId = stored.ScenarioId,
            CreatedAt = stored.CreatedAt,
            UserProfileId = stored.UserProfileId,
        };
        _conversationSaved = true;
        _started = true;
        foreach (var chunk in stored.Chunks ?? [])
            _saved.Add(chunk.Id);
    }

    /// <summary>An earlier conversation the learner resumes: its row and messages are saved already.</summary>
    public static ConversationTranscript Resume(Conversation stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return new ConversationTranscript(stored);
    }

    public string ConversationId => _conversation.Id;

    public string Language => _conversation.Language;

    public string? ScenarioId => _conversation.ScenarioId;

    /// <summary>True once the conversation's row is in the store.</summary>
    public bool IsSaved => _conversationSaved;

    /// <summary>True while a message or grade waits after a save that failed; an opening line held before the first message does not count.</summary>
    public bool HasUnsaved => _queued.Count > 0 && _started;

    public bool IsMessageSaved(ConversationChunk chunk) => _saved.Contains(chunk.Id);

    /// <summary>
    /// Keeps a message without saving it: the persona's opening line before the learner says
    /// anything. It is saved with the first <see cref="SaveAsync"/>.
    /// </summary>
    public void Hold(ConversationChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        chunk.ConversationId = _conversation.Id;
        if (!_queued.Contains(chunk))
            _queued.Add(chunk);
    }

    /// <summary>
    /// Saves <paramref name="chunks"/> (new messages, or messages whose grade changed) after
    /// anything still queued, making the conversation first when it is new. False when anything
    /// is still unsaved afterwards; it stays queued for the next save.
    /// </summary>
    public async Task<bool> SaveAsync(IConversationStore store, IEnumerable<ConversationChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(chunks);
        var acquired = false;
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            foreach (var chunk in chunks)
            {
                chunk.ConversationId = _conversation.Id;
                if (!_queued.Contains(chunk))
                    _queued.Add(chunk);
            }
            _started = true;
            if (_queued.Count == 0)
                return true;
            if (!_conversationSaved)
            {
                if (await store.SaveConversationAsync(_conversation).ConfigureAwait(false) is null)
                    return false;
                _conversationSaved = true;
            }
            while (_queued.Count > 0)
            {
                var next = _queued[0];
                if (!await store.SaveConversationChunkAsync(next).ConfigureAwait(false))
                    return false;
                _saved.Add(next.Id);
                _queued.RemoveAt(0);
            }
            return true;
        }
        finally
        {
            if (acquired)
                _gate.Release();
        }
    }

    public Task<bool> SaveAsync(IConversationStore store, params ConversationChunk[] chunks) =>
        SaveAsync(store, (IEnumerable<ConversationChunk>)chunks);

    /// <summary>
    /// Takes back a message the learner sent that got no reply (the web returns it to the input
    /// box): an unsaved one leaves the queue, a saved one is deleted. False when the delete failed.
    /// </summary>
    public async Task<bool> ForgetAsync(IConversationStore store, ConversationChunk chunk,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(chunk);
        var acquired = false;
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            _queued.Remove(chunk);
            if (!_saved.Contains(chunk.Id))
                return true;
            if (!await store.DeleteConversationChunkAsync(chunk.Id).ConfigureAwait(false))
                return false;
            _saved.Remove(chunk.Id);
            return true;
        }
        finally
        {
            if (acquired)
                _gate.Release();
        }
    }
}

/// <summary>One earlier conversation in the history list.</summary>
public sealed record ConversationSummary(
    string Id,
    DateTime LastMessageAt,
    string? ScenarioId,
    string Language,
    int MessageCount,
    string Preview);

public static class ConversationHistory
{
    /// <summary>Longest preview shown for a conversation, in characters.</summary>
    public const int PreviewLength = 80;

    /// <summary>
    /// The learner's conversations in <paramref name="language"/> that hold a message of theirs
    /// (an opening line whose only answer got no reply is not a conversation to continue), the
    /// most recently used first. The preview is the latest message.
    /// </summary>
    public static IReadOnlyList<ConversationSummary> Summaries(IEnumerable<Conversation> conversations, string language) =>
        [.. conversations
            .Where(conversation => string.Equals(conversation.Language, language, StringComparison.OrdinalIgnoreCase))
            .Select(conversation => (conversation, chunks: (conversation.Chunks ?? [])
                .Where(chunk => !string.IsNullOrWhiteSpace(chunk.Text)).OrderBy(chunk => chunk.SentTime).ToList()))
            .Where(item => item.chunks.Any(chunk => chunk.Role == ConversationRole.User))
            .Select(item => new ConversationSummary(
                item.conversation.Id,
                DateTime.SpecifyKind(item.chunks[^1].SentTime, DateTimeKind.Utc),
                item.conversation.ScenarioId,
                item.conversation.Language,
                item.chunks.Count,
                Preview(item.chunks[^1].Text!)))
            .OrderByDescending(summary => summary.LastMessageAt)
            .ThenByDescending(summary => summary.Id, StringComparer.Ordinal)];

    private static string Preview(string text)
    {
        var line = string.Join(' ', text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length <= PreviewLength ? line : string.Concat(line.AsSpan(0, PreviewLength - 1), "…");
    }
}
