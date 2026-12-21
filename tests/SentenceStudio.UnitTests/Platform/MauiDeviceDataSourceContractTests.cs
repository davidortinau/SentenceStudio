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
/// puts no EF database or CoreSync back.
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

    [Fact]
    public void The_host_uses_the_device_stores_and_sync_v2()
    {
        var source = Source();
        Assert.Single(Regex.Matches(source, @"\.AddSharedUiDeviceData\("));
        foreach (var banned in new[]
                 {
                     "AddDataServices(", "AddSyncServices(", "AddOwnerCheckedSync(", "Services.SyncService",
                     "NumberContentSeeder", "SeedPredefinedScenariosAsync", "ApplicationDbContext", "CoreSync",
                     "EntityFrameworkCore", "MigrationValidation",
                 })
            Assert.False(source.Contains(banned, StringComparison.Ordinal),
                $"The MAUI host must not use {banned}.");
    }

    [Fact]
    public void The_shared_page_composition_comes_after_auth_and_the_api_clients()
    {
        var source = Source();
        var auth = source.IndexOf(".AddAuthServices(", StringComparison.Ordinal);
        var api = source.IndexOf(".AddApiClients(", StringComparison.Ordinal);
        var device = source.IndexOf(".AddSharedUiDeviceData(", StringComparison.Ordinal);
        Assert.True(auth > 0 && api > auth && device > api,
            "AddSharedUiDeviceData replaces what AddAuthServices and AddApiClients register, so it comes after them.");
    }
}
