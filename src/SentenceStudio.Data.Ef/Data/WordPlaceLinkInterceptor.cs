using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// Runs <see cref="WordPlaceLinks"/> after any save that brought or changed a text or a word, so every
/// path on the server (the web, imports, Sam, the workers) links them without asking for it. A
/// device's push writes its rows with SQL and does this in its repairs instead.
/// </summary>
/// <remarks>
/// It runs once the save is committed, with a connection of its own: an import of many words is one run, and a failure
/// is logged and never fails the save.
/// </remarks>
public sealed class WordPlaceLinkInterceptor : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private static readonly WordPlaceLinkInterceptor Instance = new();
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    private readonly ConditionalWeakTable<DbContext, Changes> _changes = [];

    private WordPlaceLinkInterceptor()
    {
    }

    public static DbContextOptionsBuilder AddTo(DbContextOptionsBuilder options) => options.AddInterceptors(Instance);

    private sealed class Changes
    {
        /// <summary>What the save in progress writes.</summary>
        public List<(string Owner, string Id, bool IsText)> Saving { get; } = [];

        /// <summary>What is saved, and waits for its transaction to commit.</summary>
        public HashSet<(string Owner, string Id, bool IsText)> Saved { get; } = [];
    }

    /// <summary>
    /// A text was written with SQL (<c>ExecuteUpdate</c>), which no save reports: its words are linked now, or when the
    /// open transaction commits. Nothing happens in a host without the interceptor.
    /// </summary>
    public static async Task TextWrittenAsync(ApplicationDbContext db, string owner, string resourceId)
    {
        if (string.IsNullOrWhiteSpace(owner)
            || db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.Interceptors?.Contains(Instance) != true)
            return;
        Instance._changes.GetOrCreateValue(db).Saved.Add((owner, resourceId, true));
        if (db.Database.CurrentTransaction is null)
            await Instance.LinkAsync(db);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ApplicationDbContext db)
            Collect(db);
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ApplicationDbContext db && _changes.TryGetValue(db, out var changes))
        {
            changes.Saved.UnionWith(changes.Saving);
            changes.Saving.Clear();
            if (db.Database.CurrentTransaction is null)
                await LinkAsync(db);
        }
        return result;
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } db && _changes.TryGetValue(db, out var changes))
            changes.Saving.Clear();
        return Task.CompletedTask;
    }

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        eventData.Context is ApplicationDbContext db ? LinkAsync(db) : Task.CompletedTask;

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } db && _changes.TryGetValue(db, out var changes))
            changes.Saved.Clear();
        return Task.CompletedTask;
    }

    private void Collect(ApplicationDbContext db)
    {
        List<(string, string, bool)>? found = null;
        foreach (var entry in db.ChangeTracker.Entries<LearningResource>())
            if (!entry.Entity.IsSmartResource && !string.IsNullOrWhiteSpace(entry.Entity.Transcript)
                && !VocabularyWordOwnership.IsOwnerless(entry.Entity.UserProfileId)
                && (entry.State == EntityState.Added || entry.State == EntityState.Modified
                    && (entry.Property(resource => resource.Transcript).IsModified || entry.Property(resource => resource.Language).IsModified)))
                (found ??= []).Add((entry.Entity.UserProfileId!, entry.Entity.Id, true));
        foreach (var entry in db.ChangeTracker.Entries<VocabularyWord>())
            if (!VocabularyWordOwnership.IsOwnerless(entry.Entity.UserProfileId)
                && (entry.State == EntityState.Added || entry.State == EntityState.Modified
                    && (entry.Property(word => word.TargetLanguageTerm).IsModified || entry.Property(word => word.Lemma).IsModified
                        || entry.Property(word => word.Language).IsModified)))
                (found ??= []).Add((entry.Entity.UserProfileId!, entry.Entity.Id, false));
        if (found is null)
        {
            if (_changes.TryGetValue(db, out var old))
                old.Saving.Clear();
            return;
        }
        var changes = _changes.GetOrCreateValue(db);
        changes.Saving.Clear();
        changes.Saving.AddRange(found);
    }

    private async Task LinkAsync(ApplicationDbContext saved)
    {
        if (!_changes.TryGetValue(saved, out var changes) || changes.Saved.Count == 0)
            return;
        var work = changes.Saved.ToArray();
        changes.Saved.Clear();
        if (!HiddenRows.Supported(saved))
            return;
        // The save stands whatever happens here, so a caller that gives up does not stop it half-way.
        using var time = new CancellationTokenSource(Longest);
        try
        {
            await using var db = new ApplicationDbContext((DbContextOptions<ApplicationDbContext>)saved.GetService<IDbContextOptions>());
            foreach (var owner in work.GroupBy(change => change.Owner, StringComparer.Ordinal))
            {
                var result = await WordPlaceLinks.LinkTextsAsync(db, owner.Key,
                    owner.Where(change => change.IsText).Select(change => change.Id).ToArray(), time.Token);
                result += await WordPlaceLinks.LinkWordsAsync(db, owner.Key,
                    owner.Where(change => !change.IsText).Select(change => change.Id).ToArray(), time.Token);
                if (!result.Finished)
                    Logger(saved)?.LogWarning("Words were looked for in {Texts} texts; the rest is over what one save reads", result.Texts);
            }
        }
        catch (Exception ex)
        {
            Logger(saved)?.LogError(ex, "The save is kept, but its words were not linked to the learner's texts");
        }
    }

    private static ILogger? Logger(ApplicationDbContext db) =>
        db.GetService<ILoggerFactory>().CreateLogger("SentenceStudio.Data.WordPlaceLinks");
}
