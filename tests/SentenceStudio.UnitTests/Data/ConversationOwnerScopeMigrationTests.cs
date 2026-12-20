using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SentenceStudio;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// Static guard for the dual-provider migration pair that gives the legacy
/// Conversation activity an owner column. A SQLite copy missing
/// <c>[Migration]</c> is invisible to EF and silently no-ops on mobile — the
/// bug that shipped twice (RefreshToken 2026-05-03, ActivitySession
/// 2026-07-02).
/// </summary>
public sealed class ConversationOwnerScopeMigrationTests
{
    private const string MigrationId = "20260817021500_AddConversationOwnerScope";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "SentenceStudio.Data.Ef")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("the test must be able to locate the repository root");
        return dir!.FullName;
    }

    private static string MigrationPath(string relativeDir) => Path.Combine(
        RepoRoot(),
        "src",
        "SentenceStudio.Data.Ef",
        relativeDir.Replace('/', Path.DirectorySeparatorChar),
        $"{MigrationId}.cs");

    [Theory]
    [InlineData("Migrations", "text")]
    public void BothProviderMigrationsExistWithDiscoveryAttributes(string relativeDir, string columnType)
    {
        var path = MigrationPath(relativeDir);
        File.Exists(path).Should().BeTrue($"the {relativeDir} migration must exist at {path}");

        var source = File.ReadAllText(path);
        source.Should().Contain("[DbContext(typeof(ApplicationDbContext))]");
        source.Should().Contain($"[Migration(\"{MigrationId}\")]",
            "without this attribute EF never discovers the migration and silently skips it on mobile");
        source.Should().Contain($"type: \"{columnType}\"", "provider column types must not be swapped");
        source.Should().Contain("nullable: true",
            "existing rows have no known owner, so the column must be a nullable add");
        source.Should().NotContain("Sql(",
            "guessing ownership via backfill would hand one learner's transcript to another");
    }

    [Theory]
    [InlineData("Migrations")]
    public void MigrationIsAddColumnOnlyAndReversible(string relativeDir)
    {
        var source = File.ReadAllText(MigrationPath(relativeDir));

        source.Should().Contain("AddColumn<string>");
        source.Should().Contain("table: \"Conversation\"");
        source.Should().Contain("table: \"ConversationChunk\"");
        source.Should().Contain("CreateIndex");

        source.Should().Contain("DropColumn");
        source.Should().Contain("DropIndex", "Down must undo the indexes it created");

        source.Should().NotContain("DropTable");
        source.Should().NotContain("AlterColumn");
        source.Should().NotContain("UPDATE ");
        source.Should().NotContain("DELETE ");
    }

    [Theory]
    [InlineData("Migrations")]
    public void ModelSnapshotCarriesOwnerColumnForBothProviders(string relativeDir)
    {
        var path = Path.Combine(
            RepoRoot(),
            "src",
            "SentenceStudio.Data.Ef",
            relativeDir.Replace('/', Path.DirectorySeparatorChar),
            "ApplicationDbContextModelSnapshot.cs");

        var source = File.ReadAllText(path);
        var conversation = SnapshotSection(source, "SentenceStudio.Shared.Models.Conversation\"");
        var chunk = SnapshotSection(source, "SentenceStudio.Shared.Models.ConversationChunk\"");

        conversation.Should().Contain("b.Property<string>(\"UserProfileId\")");
        conversation.Should().Contain("b.HasIndex(\"UserProfileId\")");
        chunk.Should().Contain("b.Property<string>(\"UserProfileId\")");
        chunk.Should().Contain("b.HasIndex(\"UserProfileId\")");
    }

    private static string SnapshotSection(string source, string entityMarker)
    {
        var start = source.IndexOf(entityMarker, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"the snapshot must configure {entityMarker}");

        var end = source.IndexOf("modelBuilder.Entity(", start + entityMarker.Length, StringComparison.Ordinal);
        return end < 0 ? source[start..] : source[start..end];
    }
}
