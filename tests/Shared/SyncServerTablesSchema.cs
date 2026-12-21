using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;
using SentenceStudio.Shared.Migrations;

namespace SentenceStudio.Tests.Shared;

/// <summary>
/// Adds the device sync's server tables (AddSyncHiddenRowAndFieldTime) to a PostgreSQL database
/// made with EnsureCreated, which runs no migrations and leaves out tables the model excludes from
/// them. Every word, progress, sentence and pair query reads "SyncHiddenRow" (the hidden-rows
/// filter), so such a database needs it. The SQL is the migration's own.
/// </summary>
internal static class SyncServerTablesSchema
{
    internal static async Task ApplyAsync(ApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        if (!HiddenRows.Supported(db))
            return;
        var migration = new AddSyncHiddenRowAndFieldTime
        {
            ActiveProvider = db.Database.ProviderName
                ?? throw new InvalidOperationException("The context has no database provider."),
        };
        foreach (var command in db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken).ConfigureAwait(false);
    }
}
