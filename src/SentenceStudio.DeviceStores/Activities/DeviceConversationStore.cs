using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="IConversationStore"/> in plain SQL on the signed-in learner's device database, with
/// the owner checks of <c>ConversationRepository</c>. Each save and delete is queued for the server
/// (<c>row.upsert</c>, <c>row.delete</c>; docs/sync-contract.md), so the web and the learner's other
/// devices hold the same conversations; deleting a conversation on the server removes its messages.
/// </summary>
public sealed class DeviceConversationStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceConversationStore> logger)
    : IConversationStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<List<Conversation>> GetAllConversationsAsync()
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetAllConversationsAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return [];
        var conversations = await connection.QueryAsync(
            "SELECT * FROM \"Conversation\" WHERE \"UserProfileId\" = @owner ORDER BY \"CreatedAt\" DESC",
            ReadConversation, CancellationToken.None, ("@owner", owner)).ConfigureAwait(false);
        foreach (var conversation in conversations)
            conversation.Chunks = await ChunksAsync(connection, owner, conversation.Id).ConfigureAwait(false);
        return conversations;
    }

    public async Task<Conversation?> GetMostRecentConversationAsync()
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetMostRecentConversationAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return null;
        var conversation = await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"Conversation\" WHERE \"UserProfileId\" = @owner ORDER BY \"CreatedAt\" DESC, \"Id\" DESC LIMIT 1",
            ReadConversation, CancellationToken.None, ("@owner", owner)).ConfigureAwait(false);
        if (conversation is not null)
            conversation.Chunks = await ChunksAsync(connection, owner, conversation.Id).ConfigureAwait(false);
        return conversation;
    }

    public async Task<Conversation?> GetConversationAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetConversationAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return null;
        var conversation = await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"Conversation\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            ReadConversation, CancellationToken.None, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
        if (conversation is not null)
            conversation.Chunks = await ChunksAsync(connection, owner, conversation.Id).ConfigureAwait(false);
        return conversation;
    }

    public async Task<List<ConversationChunk>> GetConversationChunksAsync(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            return [];
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetConversationChunksAsync),
            CancellationToken.None).ConfigureAwait(false);
        return connection is null ? [] : await ChunksAsync(connection, owner, conversationId).ConfigureAwait(false);
    }

    public async Task<string?> SaveConversationAsync(Conversation conversation)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(SaveConversationAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return null;
        if (string.IsNullOrWhiteSpace(conversation.Id))
            conversation.Id = Guid.NewGuid().ToString();
        if (conversation.CreatedAt == default)
            conversation.CreatedAt = DateTime.UtcNow;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                var stored = await StoredOwnerAsync(connection, transaction, "Conversation", conversation.Id)
                    .ConfigureAwait(false);
                if (stored.Found && stored.Owner != owner)
                {
                    // An update is not a claim: an unowned or another learner's row stays theirs.
                    logger.LogWarning("SaveConversationAsync refused: the conversation is not the active learner's.");
                    return null;
                }
                conversation.UserProfileId = owner;
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "Conversation" ("Id", "CreatedAt", "Language", "ScenarioId", "UserProfileId")
                    VALUES (@id, @created, @language, @scenario, @owner)
                    ON CONFLICT ("Id") DO UPDATE SET "CreatedAt" = @created, "Language" = @language,
                        "ScenarioId" = @scenario
                    """, CancellationToken.None, ("@id", conversation.Id), ("@created", conversation.CreatedAt),
                    ("@language", conversation.Language), ("@scenario", conversation.ScenarioId), ("@owner", owner))
                    .ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "Conversation", conversation.Id,
                [
                    ("CreatedAt", conversation.CreatedAt), ("Language", conversation.Language),
                    ("ScenarioId", conversation.ScenarioId),
                ], DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
                return conversation.Id;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A conversation was not saved.");
            return null;
        }
    }

    public async Task<bool> SaveConversationChunkAsync(ConversationChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(SaveConversationChunkAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return false;
        if (string.IsNullOrWhiteSpace(chunk.Id))
            chunk.Id = Guid.NewGuid().ToString();
        if (chunk.SentTime == default)
            chunk.SentTime = DateTime.UtcNow;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                var parent = await StoredOwnerAsync(connection, transaction, "Conversation", chunk.ConversationId)
                    .ConfigureAwait(false);
                var stored = await StoredOwnerAsync(connection, transaction, "ConversationChunk", chunk.Id)
                    .ConfigureAwait(false);
                if (!parent.Found || parent.Owner != owner || (stored.Found && stored.Owner != owner))
                {
                    logger.LogWarning(
                        "SaveConversationChunkAsync refused: the conversation or chunk is not the active learner's.");
                    return false;
                }
                chunk.UserProfileId = owner;
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "ConversationChunk" ("Id", "SentTime", "Author", "ConversationId", "Role",
                        "GrammarCorrectionsJson", "Text", "Comprehension", "ComprehensionNotes", "UserProfileId")
                    VALUES (@id, @sent, @author, @conversation, @role, @corrections, @text, @comprehension, @notes, @owner)
                    ON CONFLICT ("Id") DO UPDATE SET "SentTime" = @sent, "Author" = @author, "Role" = @role,
                        "GrammarCorrectionsJson" = @corrections, "Text" = @text, "Comprehension" = @comprehension,
                        "ComprehensionNotes" = @notes
                    """, CancellationToken.None, ("@id", chunk.Id), ("@sent", chunk.SentTime),
                    ("@author", chunk.Author), ("@conversation", chunk.ConversationId), ("@role", (int)chunk.Role),
                    ("@corrections", chunk.GrammarCorrectionsJson), ("@text", chunk.Text),
                    ("@comprehension", chunk.Comprehension), ("@notes", chunk.ComprehensionNotes), ("@owner", owner))
                    .ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "ConversationChunk", chunk.Id,
                [
                    ("SentTime", chunk.SentTime), ("Author", chunk.Author), ("ConversationId", chunk.ConversationId),
                    ("Role", (int)chunk.Role), ("GrammarCorrectionsJson", chunk.GrammarCorrectionsJson),
                    ("Text", chunk.Text), ("Comprehension", chunk.Comprehension),
                    ("ComprehensionNotes", chunk.ComprehensionNotes),
                ], DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A conversation chunk was not saved.");
            return false;
        }
    }

    public async Task<bool> DeleteConversationAsync(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            return false;
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(DeleteConversationAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return false;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                if (await connection.ExecuteAsync(transaction,
                        "DELETE FROM \"Conversation\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                        CancellationToken.None, ("@id", conversationId), ("@owner", owner)).ConfigureAwait(false) == 0)
                {
                    logger.LogWarning("DeleteConversationAsync refused: the conversation is not the active learner's.");
                    return false;
                }
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"ConversationChunk\" WHERE \"ConversationId\" = @id AND \"UserProfileId\" = @owner",
                    CancellationToken.None, ("@id", conversationId), ("@owner", owner)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "Conversation", conversationId,
                    DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A conversation was not deleted.");
            return false;
        }
    }

    public async Task<bool> DeleteConversationChunkAsync(string chunkId)
    {
        if (string.IsNullOrWhiteSpace(chunkId))
            return false;
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(DeleteConversationChunkAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return false;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                if (await connection.ExecuteAsync(transaction,
                        "DELETE FROM \"ConversationChunk\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                        CancellationToken.None, ("@id", chunkId), ("@owner", owner)).ConfigureAwait(false) == 0)
                {
                    logger.LogWarning("DeleteConversationChunkAsync refused: the message is not the active learner's.");
                    return false;
                }
                await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "ConversationChunk", chunkId,
                    DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A conversation message was not deleted.");
            return false;
        }
    }

    private static async Task<(bool Found, string? Owner)> StoredOwnerAsync(SqliteConnection connection,
        SqliteTransaction transaction, string table, string id) =>
        await connection.FirstOrDefaultAsync(transaction,
            $"SELECT \"UserProfileId\" FROM \"{table}\" WHERE \"Id\" = @id",
            r => (Found: true, Owner: r.StrOrNull("UserProfileId")), CancellationToken.None, ("@id", id))
            .ConfigureAwait(false);

    private static Task<List<ConversationChunk>> ChunksAsync(SqliteConnection connection, string owner, string id) =>
        connection.QueryAsync(
            """
            SELECT * FROM "ConversationChunk" WHERE "ConversationId" = @id AND "UserProfileId" = @owner
            ORDER BY "SentTime"
            """, ReadChunk, CancellationToken.None, ("@id", id), ("@owner", owner));

    private static Conversation ReadConversation(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        CreatedAt = reader.Time("CreatedAt"),
        Language = reader.Str("Language"),
        ScenarioId = reader.StrOrNull("ScenarioId"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };

    private static ConversationChunk ReadChunk(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        SentTime = reader.Time("SentTime"),
        Author = reader.StrOrNull("Author"),
        ConversationId = reader.Str("ConversationId"),
        Role = (ConversationRole)reader.Int("Role"),
        GrammarCorrectionsJson = reader.StrOrNull("GrammarCorrectionsJson"),
        Text = reader.StrOrNull("Text"),
        Comprehension = reader.Double("Comprehension"),
        ComprehensionNotes = reader.StrOrNull("ComprehensionNotes"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };
}
