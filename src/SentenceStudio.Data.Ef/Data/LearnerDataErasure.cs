using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// Removes everything a learner made or did, for the deletion of their account. The tables come from the
/// model: one that is added later and names its owner is covered without anybody remembering it here.
/// </summary>
/// <remarks>
/// The sign-in account and the profile are not among them; the caller removes those last. Rows without an
/// owner are left alone, because whose they were cannot be known.
/// </remarks>
public static class LearnerDataErasure
{
    /// <summary>The tables with an owner, each after those that refer to it, with the column that names the owner.</summary>
    public static IReadOnlyList<(string Table, string Owner)> Tables(IModel model)
    {
        var owned = model.GetEntityTypes().Where(type => type.GetTableName() is not null && OwnerColumn(type) is not null).ToList();
        var ordered = new List<(string, string)>();
        var done = new HashSet<IEntityType>();
        foreach (var type in owned.OrderBy(type => type.GetTableName(), StringComparer.Ordinal))
            Add(type);
        // Words last: a resource takes its links with it, and only then a link shows that somebody else uses the word.
        return [.. ordered.OrderBy(each => each.Item1 == "VocabularyWord")];

        void Add(IEntityType type)
        {
            if (!done.Add(type))
                return;
            foreach (var child in type.GetReferencingForeignKeys().Select(key => key.DeclaringEntityType).Where(owned.Contains))
                Add(child);
            ordered.Add((type.GetTableName()!, OwnerColumn(type)!));
        }
    }

    /// <summary>The column with the learner's profile ID; null for a table that names none, and for what belongs to the sign-in account.</summary>
    public static string? OwnerColumn(IEntityType type)
    {
        if (type.ClrType == typeof(ApplicationUser) || type.ClrType == typeof(RefreshToken) || type.ClrType == typeof(UserProfile)
            || type.ClrType.Namespace == typeof(IdentityUser).Namespace)
            return null;
        var table = StoreObjectIdentifier.Create(type, StoreObjectType.Table);
        return (type.FindProperty("UserProfileId") ?? type.FindProperty("UserId")) is { } owner && table is { } at ? owner.GetColumnName(at) : null;
    }

    /// <returns>How many rows went.</returns>
    public static async Task<int> DeleteAsync(ApplicationDbContext db, string owner, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var gone = 0;
        // When a word was put into a text or taken out of it is kept under both their IDs, and is found only while the text is there.
        if (db.Database.IsNpgsql())
            await ExecuteAsync(db, """
                DELETE FROM "SyncFieldTime" f USING "LearningResource" r
                WHERE r."UserProfileId" = @owner AND f."TableName" = 'ResourceVocabularyMapping' AND f."RowId" LIKE r."Id" || '/%'
                """, owner, cancellationToken);
        foreach (var (table, column) in Tables(db.Model))
        {
            if (table == "VocabularyWord")
                await ReleaseSharedWordsAsync(db, owner, cancellationToken);
            // A row that another row of its own table still refers to goes in the next round.
            int round;
            do
            {
                round = await ExecuteAsync(db, $"DELETE FROM \"{table}\" WHERE \"{column}\" = @owner{Leaves(db.Model, table)}", owner, cancellationToken);
                gone += round;
            }
            while (round > 0 && Leaves(db.Model, table).Length > 0);
        }
        gone += await ForgetSyncAsync(db, owner, cancellationToken);
        return gone;
    }

    /// <summary>
    /// The record of changes for the learner's devices, which names rows by ID. The triggers write it when the
    /// transaction ends, so they are asked to do it now.
    /// </summary>
    public static async Task<int> ForgetSyncAsync(ApplicationDbContext db, string owner, CancellationToken cancellationToken = default)
    {
        if (!db.Database.IsNpgsql())
            return 0;
        if (db.Database.CurrentTransaction is not null)
            await ExecuteAsync(db, "SET CONSTRAINTS ALL IMMEDIATE", null, cancellationToken);
        await ExecuteAsync(db, """
            DELETE FROM "SyncFieldTime" f USING "SyncChange" c
            WHERE c."OwnerId" = @owner AND f."TableName" = c."TableName" AND f."RowId" = c."RowId"
            """, owner, cancellationToken);
        // A word that was merged into another is gone already, and only the merge still names it.
        await ExecuteAsync(db, """
            DELETE FROM "SyncFieldTime" f USING "SyncWordMerge" m
            WHERE m."OwnerId" = @owner AND f."TableName" = 'VocabularyWord' AND f."RowId" = m."MergedId"
            """, owner, cancellationToken);
        // Not counted: the log of a deletion is no data of the learner's.
        foreach (var table in new[] { "SyncChange", "SyncAppliedChange", "SyncHiddenRow", "SyncWordMerge", "SyncDeletion", "SyncOwnerVersion" })
            await ExecuteAsync(db, $"DELETE FROM \"{table}\" WHERE \"OwnerId\" = @owner", owner, cancellationToken);
        return 0;
    }

    /// <summary>
    /// A word that another learner's data uses stays for them, without an owner: deleting it would take their
    /// progress, sentences and links with it.
    /// </summary>
    private static Task<int> ReleaseSharedWordsAsync(ApplicationDbContext db, string owner, CancellationToken cancellationToken) => ExecuteAsync(db, """
        UPDATE "VocabularyWord" SET "UserProfileId" = NULL WHERE "UserProfileId" = @owner AND (
            EXISTS (SELECT 1 FROM "VocabularyProgress" p WHERE p."VocabularyWordId" = "VocabularyWord"."Id")
            OR EXISTS (SELECT 1 FROM "ExampleSentence" s WHERE s."VocabularyWordId" = "VocabularyWord"."Id")
            OR EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m WHERE m."VocabularyWordId" = "VocabularyWord"."Id")
            OR EXISTS (SELECT 1 FROM "MinimalPair" a WHERE a."VocabularyWordAId" = "VocabularyWord"."Id" OR a."VocabularyWordBId" = "VocabularyWord"."Id")
            OR EXISTS (SELECT 1 FROM "MinimalPairAttempt" t WHERE t."PromptWordId" = "VocabularyWord"."Id" OR t."SelectedWordId" = "VocabularyWord"."Id"))
        """, owner, cancellationToken);

    // Only where the database refuses to delete a row that another of the same table refers to.
    private static string Leaves(IModel model, string table) => string.Concat(model.GetEntityTypes().Where(type => type.GetTableName() == table)
        .SelectMany(type => type.GetForeignKeys()).Where(key => key.PrincipalEntityType == key.DeclaringEntityType && key.DeleteBehavior == DeleteBehavior.Restrict)
        .Select(key => $" AND NOT EXISTS (SELECT 1 FROM \"{table}\" child WHERE child.\"{key.Properties[0].GetColumnName()}\" = \"{table}\".\"{key.PrincipalKey.Properties[0].GetColumnName()}\")"));

    private static async Task<int> ExecuteAsync(ApplicationDbContext db, string sql, string? owner, CancellationToken cancellationToken)
    {
        object[] parameters = [];
        if (owner is not null)
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.Value) = ("@owner", owner);
            parameters = [parameter];
        }
        return await db.Database.ExecuteSqlRawAsync(sql, parameters, cancellationToken);
    }
}
