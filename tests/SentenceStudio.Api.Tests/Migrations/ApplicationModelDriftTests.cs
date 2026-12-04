using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Tests.Migrations;

/// <summary>
/// Every model change has its PostgreSQL migration. The hosts ignore EF's own startup check
/// (PendingModelChangesWarning) because the legacy timestamp switch they all set makes every
/// DateTime column differ from the snapshot; this is that check without those differences, over
/// the whole model, so a missing migration still fails (AGENTS.md, Data, owners and migrations).
/// </summary>
public sealed class ApplicationModelDriftTests
{
    [Fact]
    public void Every_model_change_has_its_PostgreSQL_migration()
    {
        // The API, WebApp and Workers set this process-wide.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=unused;Database=unused").Options);

        var snapshot = db.GetService<IModelRuntimeInitializer>().Initialize(
            db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model, designTime: true);
        var model = db.GetService<IDesignTimeModel>().Model;
        var differences = db.GetService<IMigrationsModelDiffer>()
            .GetDifferences(snapshot.GetRelationalModel(), model.GetRelationalModel())
            .Where(operation => !IsTimestampOnly(operation))
            .Select(Describe)
            .ToList();

        Assert.True(differences.Count == 0,
            "The model has changes without a migration:\n" + string.Join("\n", differences));
    }

    // The legacy switch changes how every DateTime column reads (with or without time zone) and
    // nothing else about it.
    private static bool IsTimestampOnly(MigrationOperation operation) =>
        operation is AlterColumnOperation alter
        && IsTimestamp(alter.ColumnType) && IsTimestamp(alter.OldColumn.ColumnType)
        && alter.IsNullable == alter.OldColumn.IsNullable
        && Equals(alter.DefaultValue, alter.OldColumn.DefaultValue)
        && alter.DefaultValueSql == alter.OldColumn.DefaultValueSql
        && alter.ComputedColumnSql == alter.OldColumn.ComputedColumnSql;

    private static bool IsTimestamp(string? type) =>
        type is not null && type.StartsWith("timestamp", StringComparison.Ordinal);

    private static string Describe(MigrationOperation operation) => operation switch
    {
        AlterColumnOperation alter => $"AlterColumn {alter.Table}.{alter.Name} {alter.OldColumn.ColumnType}->{alter.ColumnType} nullable {alter.OldColumn.IsNullable}->{alter.IsNullable}",
        ColumnOperation column => $"{operation.GetType().Name} {column.Table}.{column.Name}",
        TableOperation table => $"{operation.GetType().Name} {table.Name}",
        CreateIndexOperation index => $"CreateIndex {index.Table}.{index.Name}",
        DropIndexOperation index => $"DropIndex {index.Table}.{index.Name}",
        _ => operation.GetType().Name,
    };
}
