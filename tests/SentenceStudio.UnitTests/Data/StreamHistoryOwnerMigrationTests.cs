using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using PgMigration = SentenceStudio.Shared.Migrations.AddStreamHistoryOwnerScope;

namespace SentenceStudio.UnitTests.Data;

public sealed class StreamHistoryOwnerMigrationTests
{
    private const string MigrationId = "20260927100455_AddStreamHistoryOwnerScope";
    private const string IndexName = "IX_StreamHistory_UserProfileId_CreatedAt";

    [Fact]
    public void TheMigrationIsDiscovered()
    {
        typeof(PgMigration).GetCustomAttribute<DbContextAttribute>()!.ContextType
            .Should().Be(typeof(ApplicationDbContext));
        typeof(PgMigration).GetCustomAttribute<MigrationAttribute>()!.Id.Should().Be(MigrationId);

        using var postgres = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql("Host=localhost;Database=discovery_only;Username=discovery")
                .Options);
        postgres.GetService<IMigrationsAssembly>().Migrations.Keys.Should().Contain(MigrationId);
    }

    [Fact]
    public void UpAddsOnlyANullableOwnerAndIndex_WithoutClaimingLegacyData()
    {
        var migration = new PgMigration();
        var addColumn = migration.UpOperations.OfType<AddColumnOperation>()
            .Should().ContainSingle().Which;
        addColumn.Table.Should().Be("StreamHistory");
        addColumn.Name.Should().Be(nameof(StreamHistory.UserProfileId));
        addColumn.ColumnType.Should().Be("text");
        addColumn.IsNullable.Should().BeTrue();

        var index = migration.UpOperations.OfType<CreateIndexOperation>()
            .Should().ContainSingle().Which;
        index.Table.Should().Be("StreamHistory");
        index.Name.Should().Be(IndexName);
        index.Columns.Should().Equal("UserProfileId", "CreatedAt");
        migration.UpOperations.Should().HaveCount(2);
        migration.UpOperations.Should().NotContain(op =>
            typeof(SqlOperation).IsInstanceOfType(op)
            || typeof(DeleteDataOperation).IsInstanceOfType(op)
            || typeof(DropTableOperation).IsInstanceOfType(op)
            || typeof(AlterColumnOperation).IsInstanceOfType(op));

        migration.DownOperations.OfType<DropIndexOperation>()
            .Should().ContainSingle().Which.Name.Should().Be(IndexName);
        migration.DownOperations.OfType<DropColumnOperation>()
            .Should().ContainSingle().Which.Name.Should().Be(nameof(StreamHistory.UserProfileId));
    }

    [Fact]
    public void TheSnapshotContainsTheOwnerMappingAndOwnerFirstIndex()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null
            && !Directory.Exists(Path.Combine(root.FullName, "src", "SentenceStudio.Data.Ef")))
            root = root.Parent;
        root.Should().NotBeNull();

        var snapshot = File.ReadAllText(Path.Combine(
            root!.FullName, "src", "SentenceStudio.Data.Ef", "Migrations",
            "ApplicationDbContextModelSnapshot.cs"));
        var start = snapshot.IndexOf(
            "modelBuilder.Entity(\"SentenceStudio.Shared.Models.StreamHistory\"", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1);
        var end = snapshot.IndexOf("modelBuilder.Entity(", start + 1, StringComparison.Ordinal);
        var section = end < 0 ? snapshot[start..] : snapshot[start..end];

        var ownerPropertyStart = section.IndexOf(
            "b.Property<string>(\"UserProfileId\")", StringComparison.Ordinal);
        ownerPropertyStart.Should().BeGreaterThan(-1);
        var nextProperty = section.IndexOf(
            "b.Property<", ownerPropertyStart + 1, StringComparison.Ordinal);
        var ownerProperty = nextProperty < 0
            ? section[ownerPropertyStart..]
            : section[ownerPropertyStart..nextProperty];
        ownerProperty.Should().Contain("HasColumnType(\"text\")");
        section.Should().Contain("b.HasIndex(\"UserProfileId\", \"CreatedAt\")");
    }
}
