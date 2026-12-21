using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Conversation history in the simulation: a device starts a conversation, adds and grades
/// messages and deletes a conversation (<c>row.upsert</c>, <c>row.delete</c>), and the web starts
/// one straight in PostgreSQL. At the end the server holds every conversation not deleted with
/// every message added to it, and nothing of a deleted one; the snapshot check compares each
/// device with the server, so the web and the devices see the same history.
/// </summary>
internal sealed class ConversationSteps(string owner)
{
    private readonly HashSet<string> _conversations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    // Each message: its conversation and the last grade given to it.
    private readonly Dictionary<string, (string Conversation, double Comprehension)> _messages = new(StringComparer.Ordinal);

    public async Task<string> StepAsync(SimulatedDevice device, Random random, int step,
        SyncSimulationTests.Server server)
    {
        var store = new DeviceConversationStore(device.Databases, new Learner(owner),
            NullLogger<DeviceConversationStore>.Instance);
        var held = await device.QueryAsync("SELECT \"Id\" FROM \"Conversation\" ORDER BY \"Id\"", r => r.GetString(0));
        switch (random.Next(20))
        {
            case < 7:
            {
                var conversation = new Conversation { Language = "Korean", ScenarioId = null };
                var id = await store.SaveConversationAsync(conversation)
                    ?? throw new InvalidOperationException("The conversation was not saved.");
                _conversations.Add(id);
                var count = random.Next(1, 4);
                for (var i = 0; i < count; i++)
                    await AddMessageAsync(store, id, $"{device.Name} {step}.{i}", random);
                return $"starts conversation {id[..8]} with {count} messages";
            }
            case < 13 when held.Count > 0:
            {
                var id = held[random.Next(held.Count)];
                var message = await AddMessageAsync(store, id, $"{device.Name} {step}", random);
                return message is null
                    ? $"message to {id[..8]} skipped (not on this device)"
                    : $"adds and grades message {message[..8]} in {id[..8]}";
            }
            case < 16 when held.Count > 0:
            {
                var id = held[random.Next(held.Count)];
                if (!await store.DeleteConversationAsync(id))
                    throw new InvalidOperationException("The conversation was not deleted.");
                _deleted.Add(id);
                return $"deletes conversation {id[..8]}";
            }
            case < 20:
            {
                // The web's Conversation page writes PostgreSQL directly (ConversationRepository).
                var id = Guid.NewGuid().ToString();
                var message = Guid.NewGuid().ToString();
                await using var db = server.Harness.NewContext();
                db.Conversations.Add(new Conversation
                {
                    Id = id, UserProfileId = owner, Language = "Korean", CreatedAt = DateTime.UtcNow,
                });
                db.ConversationChunks.Add(new ConversationChunk
                {
                    Id = message, ConversationId = id, UserProfileId = owner, Author = "AI",
                    Role = ConversationRole.Assistant, Text = $"web {step}", SentTime = DateTime.UtcNow,
                });
                await db.SaveChangesAsync();
                _conversations.Add(id);
                _messages[message] = (id, 0);
                return $"the web starts conversation {id[..8]}";
            }
            default:
                return "conversation step skipped (no conversation on this device)";
        }
    }

    /// <summary>A learner's message, then the same message saved again with its grade, as a reply grades it.</summary>
    private async Task<string?> AddMessageAsync(DeviceConversationStore store, string conversation, string text,
        Random random)
    {
        var chunk = new ConversationChunk
        {
            ConversationId = conversation, Author = "Me", Role = ConversationRole.User, Text = text,
            SentTime = DateTime.UtcNow,
        };
        if (!await store.SaveConversationChunkAsync(chunk))
            return null;
        _messages[chunk.Id] = (conversation, 0);
        chunk.Comprehension = random.Next(1, 100);
        chunk.ComprehensionNotes = "graded";
        if (!await store.SaveConversationChunkAsync(chunk))
            throw new InvalidOperationException("The graded message was not saved.");
        _messages[chunk.Id] = (conversation, chunk.Comprehension);
        return chunk.Id;
    }

    public async Task CheckAsync(SyncSimulationTests.Server server)
    {
        await using var db = server.Harness.NewContext();
        var conversations = await db.Conversations.AsNoTracking().Where(c => c.UserProfileId == owner)
            .Select(c => c.Id).ToListAsync();
        Assert.Equal(_conversations.Except(_deleted).Order(StringComparer.Ordinal),
            conversations.Order(StringComparer.Ordinal));
        var messages = await db.ConversationChunks.AsNoTracking().Where(c => c.UserProfileId == owner)
            .ToDictionaryAsync(c => c.Id, c => (c.ConversationId, c.Comprehension));
        var expected = _messages.Where(m => !_deleted.Contains(m.Value.Conversation)).ToList();
        Assert.Equal(expected.Select(m => m.Key).Order(StringComparer.Ordinal),
            messages.Keys.Order(StringComparer.Ordinal));
        foreach (var (id, (conversation, comprehension)) in expected)
            Assert.Equal((conversation, comprehension), messages[id]);
    }

    private sealed class Learner(string id) : IUserScopeProvider
    {
        public string UserProfileId => id;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = id;
            return true;
        }
    }
}
