using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SentenceStudio.Data;
using PgLedgerMigration = SentenceStudio.Shared.Migrations.AddApplicationOperationLedger;

namespace SentenceStudio.UnitTests.AppOperations;

/// <summary>
/// The ledger migration's discovery and shape. Applying it to a real database is in
/// ApplicationOperationPostgresTests (Api.Tests).
/// </summary>
public sealed class ApplicationOperationMigrationTests
{
    private const string MigrationId = "20260903175044_AddApplicationOperationLedger";

    private static readonly string[] LedgerTables =
    [
        "ApplicationOperation",
        "ApplicationOperationConfirmation",
        "ApplicationOperationContinuation",
        "ApplicationOperationEvent",
        "ApplicationOperationReceipt",
        "ApplicationProtectedPayload"
    ];

    [Fact]
    public void TheMigrationCarriesExactDiscoveryAttributes()
    {
        var type = typeof(PgLedgerMigration);
        type.GetCustomAttribute<MigrationAttribute>()!.Id.Should().Be(MigrationId);
        type.GetCustomAttribute<DbContextAttribute>()!.ContextType
            .Should().Be(typeof(ApplicationDbContext));
    }

    [Fact]
    public void TheMigrationsAssemblyDiscoversTheLedgerMigration()
    {
        using var pg = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql("Host=localhost;Database=discovery_only;Username=discovery")
                .Options);
        pg.GetService<IMigrationsAssembly>().Migrations.Keys.Should().Contain(MigrationId);
    }

    [Fact]
    public void UpCreatesTheLedgerTablesAndDownDropsOnlyThem()
    {
        var migration = new PgLedgerMigration();
        migration.UpOperations.OfType<CreateTableOperation>().Select(operation => operation.Name)
            .Should().BeEquivalentTo(LedgerTables);
        migration.DownOperations.OfType<DropTableOperation>().Select(operation => operation.Name)
            .Should().BeEquivalentTo(LedgerTables);
    }
}
