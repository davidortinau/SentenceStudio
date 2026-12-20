using FluentAssertions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// The shared transcript every Conversation client saves through: the conversation is made with
/// the first message (the held opening line first), messages save in order, a failed save stays
/// queued for the next one, saves never interleave, and an unanswered message can be taken back.
/// </summary>
public sealed class ConversationTranscriptTests
{
    [Fact]
    public async Task The_opening_line_is_held_until_the_first_message_and_saved_before_it()
    {
        var store = new RecordingStore();
        var transcript = new ConversationTranscript("Korean", "scenario-1");
        var opening = Chunk("안녕하세요", ConversationRole.Assistant);

        transcript.Hold(opening);

        store.Writes.Should().BeEmpty("opening the page and leaving saves nothing");
        transcript.HasUnsaved.Should().BeFalse();
        var message = Chunk("커피 주세요", ConversationRole.User);
        (await transcript.SaveAsync(store, message)).Should().BeTrue();
        store.Writes.Should().Equal($"conversation {transcript.ConversationId}", "chunk 안녕하세요", "chunk 커피 주세요");
        store.Conversations.Single().Should().Match<Conversation>(c => c.Language == "Korean" && c.ScenarioId == "scenario-1");
        new[] { opening, message }.Should().OnlyContain(chunk => chunk.ConversationId == transcript.ConversationId);
        transcript.IsMessageSaved(message).Should().BeTrue();
    }

    [Fact]
    public async Task A_grade_saves_the_message_again_and_the_conversation_is_made_once()
    {
        var store = new RecordingStore();
        var transcript = new ConversationTranscript("Korean", null);
        var message = Chunk("커피", ConversationRole.User);
        await transcript.SaveAsync(store, message);

        message.Comprehension = 80;
        await transcript.SaveAsync(store, message, Chunk("네", ConversationRole.Assistant));

        store.Writes.Should().Equal($"conversation {transcript.ConversationId}", "chunk 커피", "chunk 커피", "chunk 네");
        store.Chunks[message.Id].Comprehension.Should().Be(80);
    }

    [Fact]
    public async Task A_failed_save_stays_queued_in_order_and_is_saved_with_the_next_message()
    {
        var store = new RecordingStore { FailChunks = true };
        var transcript = new ConversationTranscript("Korean", null);
        var first = Chunk("하나", ConversationRole.User);

        (await transcript.SaveAsync(store, first)).Should().BeFalse();
        transcript.HasUnsaved.Should().BeTrue();
        transcript.IsSaved.Should().BeTrue("the conversation row went in; its message did not");

        store.FailChunks = false;
        (await transcript.SaveAsync(store, Chunk("둘", ConversationRole.User))).Should().BeTrue();

        store.Writes.Should().Equal($"conversation {transcript.ConversationId}", "chunk 하나", "chunk 둘");
        transcript.HasUnsaved.Should().BeFalse();
    }

    [Fact]
    public async Task A_refused_conversation_saves_no_message_and_is_tried_again()
    {
        var store = new RecordingStore { FailConversation = true };
        var transcript = new ConversationTranscript("Korean", null);

        (await transcript.SaveAsync(store, Chunk("하나", ConversationRole.User))).Should().BeFalse();
        store.Chunks.Should().BeEmpty();

        store.FailConversation = false;
        (await transcript.SaveAsync(store)).Should().BeTrue();
        store.Chunks.Should().ContainSingle();
    }

    [Fact]
    public async Task Concurrent_saves_make_one_conversation_and_never_interleave()
    {
        var store = new RecordingStore { Delay = TimeSpan.FromMilliseconds(5) };
        var transcript = new ConversationTranscript("Korean", null);

        await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(i => Task.Run(() => transcript.SaveAsync(store, Chunk($"m{i}", ConversationRole.User)))));

        store.Writes.Count(write => write.StartsWith("conversation", StringComparison.Ordinal)).Should().Be(1);
        store.Chunks.Should().HaveCount(10);
        store.MaxConcurrent.Should().Be(1);
    }

    [Fact]
    public async Task An_unanswered_message_is_taken_back_unsaved_or_deleted()
    {
        var store = new RecordingStore();
        var transcript = new ConversationTranscript("Korean", null);
        var saved = Chunk("저장됨", ConversationRole.User);
        await transcript.SaveAsync(store, saved);

        (await transcript.ForgetAsync(store, saved)).Should().BeTrue();
        store.Chunks.Should().NotContainKey(saved.Id);

        store.FailChunks = true;
        var queued = Chunk("대기", ConversationRole.User);
        await transcript.SaveAsync(store, queued);
        (await transcript.ForgetAsync(store, queued)).Should().BeTrue();
        transcript.HasUnsaved.Should().BeFalse("a message never saved just leaves the queue");
    }

    [Fact]
    public async Task A_resumed_conversation_adds_to_its_row_without_making_another()
    {
        var store = new RecordingStore();
        var earlier = Chunk("예전", ConversationRole.User);
        var stored = new Conversation { Language = "Korean", ScenarioId = "s", Chunks = [earlier] };
        var transcript = ConversationTranscript.Resume(stored);

        transcript.IsMessageSaved(earlier).Should().BeTrue();
        (await transcript.SaveAsync(store, Chunk("새로", ConversationRole.User))).Should().BeTrue();

        store.Writes.Should().Equal("chunk 새로");
        store.Chunks.Values.Single().ConversationId.Should().Be(stored.Id);
    }

    [Fact]
    public void Summaries_list_the_language_newest_first_with_the_latest_line()
    {
        var now = DateTime.UtcNow;
        var conversations = new List<Conversation>
        {
            new() { Id = "old", Language = "Korean", Chunks = [Chunk("first", ConversationRole.User, now.AddHours(-2))] },
            new()
            {
                Id = "new", Language = "korean", ScenarioId = "s",
                Chunks = [Chunk("b", ConversationRole.User, now.AddMinutes(-1)), Chunk("a\nline", ConversationRole.Assistant, now.AddMinutes(-5))],
            },
            new() { Id = "spanish", Language = "Spanish", Chunks = [Chunk("hola", ConversationRole.User, now)] },
            new() { Id = "empty", Language = "Korean", Chunks = [] },
            new() { Id = "unanswered", Language = "Korean", Chunks = [Chunk("opening", ConversationRole.Assistant, now)] },
            new() { Id = "long", Language = "Korean", Chunks = [Chunk(new string('가', 200), ConversationRole.User, now.AddHours(-3))] },
        };

        var summaries = ConversationHistory.Summaries(conversations, "Korean");

        summaries.Select(summary => summary.Id).Should().Equal("new", "old", "long");
        summaries[0].Should().Match<ConversationSummary>(s => s.Preview == "b" && s.MessageCount == 2 && s.ScenarioId == "s");
        summaries[2].Preview.Should().HaveLength(ConversationHistory.PreviewLength).And.EndWith("…");
    }

    private static ConversationChunk Chunk(string text, ConversationRole role, DateTime? at = null) => new()
    {
        Text = text,
        Role = role,
        Author = role == ConversationRole.User ? "Me" : "AI",
        SentTime = at ?? DateTime.UtcNow,
    };

    private sealed class RecordingStore : IConversationStore
    {
        private int _active;
        public List<string> Writes { get; } = [];
        public List<Conversation> Conversations { get; } = [];
        public Dictionary<string, ConversationChunk> Chunks { get; } = [];
        public bool FailChunks { get; set; }
        public bool FailConversation { get; set; }
        public TimeSpan Delay { get; set; }
        public int MaxConcurrent { get; private set; }

        public Task<List<Conversation>> GetAllConversationsAsync() => throw new NotSupportedException();
        public Task<Conversation?> GetMostRecentConversationAsync() => throw new NotSupportedException();
        public Task<Conversation?> GetConversationAsync(string id) => throw new NotSupportedException();
        public Task<List<ConversationChunk>> GetConversationChunksAsync(string conversationId) => throw new NotSupportedException();
        public Task<bool> DeleteConversationAsync(string conversationId) => throw new NotSupportedException();

        public async Task<string?> SaveConversationAsync(Conversation conversation)
        {
            using var _ = Enter();
            await Task.Delay(Delay);
            if (FailConversation)
                return null;
            Conversations.Add(conversation);
            Writes.Add($"conversation {conversation.Id}");
            return conversation.Id;
        }

        public async Task<bool> SaveConversationChunkAsync(ConversationChunk chunk)
        {
            using var _ = Enter();
            await Task.Delay(Delay);
            if (FailChunks)
                return false;
            Chunks[chunk.Id] = chunk;
            Writes.Add($"chunk {chunk.Text}");
            return true;
        }

        public Task<bool> DeleteConversationChunkAsync(string chunkId) => Task.FromResult(Chunks.Remove(chunkId));

        private Exit Enter()
        {
            var active = Interlocked.Increment(ref _active);
            lock (Writes)
                MaxConcurrent = Math.Max(MaxConcurrent, active);
            return new Exit(this);
        }

        private readonly struct Exit(RecordingStore store) : IDisposable
        {
            public void Dispose() => Interlocked.Decrement(ref store._active);
        }
    }
}
