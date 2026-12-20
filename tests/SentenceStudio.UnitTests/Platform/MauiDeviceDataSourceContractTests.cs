using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SentenceStudio.UnitTests.Platform;

/// <summary>
/// The MAUI host's data composition, pinned against its source: this net11.0 project cannot
/// reference MauiCompatibility (NU1201, and the dependency rule). The composition itself is
/// built and resolved by SharedUiDeviceHostTests (UI.Tests); this checks the host calls it and
/// puts no EF database or CoreSync back outside the DEBUG migration-validation branch.
/// </summary>
public class MauiDeviceDataSourceContractTests
{
    private static string Source()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate the repository root from the test output directory.");
        var path = Path.Combine(dir!.FullName, "src", "SentenceStudio.MauiCompatibility", "Setup",
            "SentenceStudioAppBuilder.cs");
        Assert.True(File.Exists(path), $"Expected a source file at {path}");
        return File.ReadAllText(path);
    }

    /// <summary>The host's source with the migration-validation code (the else branch and its helpers) taken out.</summary>
    private static string WithoutMigrationValidation()
    {
        var source = Source();
        var start = source.IndexOf("            // Migration validation still applies the EF migrations", StringComparison.Ordinal);
        Assert.True(start > 0, "The migration-validation branch moved; update this test.");
        var end = source.IndexOf("#else", start, StringComparison.Ordinal);
        source = source.Remove(start, end - start);
        var helpers = source.IndexOf("    private static void AddMigrationValidationDataServices(", StringComparison.Ordinal);
        Assert.True(helpers > 0, "The migration-validation helpers moved; update this test.");
        var helpersEnd = source.IndexOf("#endif", helpers, StringComparison.Ordinal);
        return source.Remove(helpers, helpersEnd - helpers);
    }

    [Fact]
    public void The_host_uses_the_device_stores_and_sync_v2()
    {
        var source = WithoutMigrationValidation();
        Assert.Equal(2, Regex.Matches(source, @"\.AddSharedUiDeviceData\(").Count);
        foreach (var banned in new[]
                 {
                     "AddDataServices(", "AddSyncServices(", "AddOwnerCheckedSync(", "Services.SyncService",
                     "NumberContentSeeder", "SeedPredefinedScenariosAsync", "ApplicationDbContext", "CoreSync",
                 })
            Assert.False(source.Contains(banned, StringComparison.Ordinal),
                $"The MAUI host must not use {banned} outside migration validation.");
    }

    [Fact]
    public void The_shared_page_composition_comes_after_auth_and_the_api_clients()
    {
        var source = WithoutMigrationValidation();
        var auth = source.IndexOf(".AddAuthServices(", StringComparison.Ordinal);
        var api = source.IndexOf(".AddApiClients(", StringComparison.Ordinal);
        var device = source.IndexOf(".AddSharedUiDeviceData(", StringComparison.Ordinal);
        Assert.True(auth > 0 && api > auth && device > api,
            "AddSharedUiDeviceData replaces what AddAuthServices and AddApiClients register, so it comes after them.");
    }
}
