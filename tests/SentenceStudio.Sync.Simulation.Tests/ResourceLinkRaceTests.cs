using Microsoft.EntityFrameworkCore;
using SentenceStudio.Native;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// A word's link to a resource removed on one device and added again on another, or the same
/// device, with the changes reaching the server out of the order they were made: the later change
/// stands on the server and on every device (docs/sync-contract.md, "Links").
/// </summary>
public sealed class ResourceLinkRaceTests(SyncSimulationTests.Server server)
    : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task An_unlink_sent_after_a_later_relink_leaves_the_link()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);

        phone.Online = false;
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(phone));
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(tablet));
        await tablet.SyncAsync();
        Assert.Equal(NativeResourceMutationResult.Success, await run.LinkAsync(tablet));
        await tablet.SyncAsync();

        // The phone's unlink was made before the tablet's link, but reaches the server after it.
        phone.Online = true;
        await run.SettleAsync();

        await run.AssertLinkedEverywhereAsync(true);
    }

    [SimulationFact]
    public async Task A_link_sent_after_a_later_unlink_does_not_bring_the_link_back()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(phone));
        await run.SettleAsync();

        tablet.Online = false;
        Assert.Equal(NativeResourceMutationResult.Success, await run.LinkAsync(tablet));
        Assert.Equal(NativeResourceMutationResult.Success, await run.LinkAsync(phone));
        await phone.SyncAsync();
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(phone));
        await phone.SyncAsync();

        // The tablet's link was made before the phone's unlink, but reaches the server after it.
        tablet.Online = true;
        await run.SettleAsync();

        await run.AssertLinkedEverywhereAsync(false);
    }

    [SimulationFact]
    public async Task One_device_unlinking_and_relinking_offline_ends_linked_everywhere()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);

        phone.Online = false;
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(phone));
        // Between the phone's unlink and its relink, the tablet removes it too.
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(tablet));
        await tablet.SyncAsync();
        Assert.Equal(NativeResourceMutationResult.Success, await run.LinkAsync(phone));

        phone.Online = true;
        await run.SettleAsync();

        await run.AssertLinkedEverywhereAsync(true);
    }

    [SimulationFact]
    public async Task One_device_relinking_offline_before_another_unlinks_ends_unlinked_everywhere()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);

        phone.Online = false;
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(phone));
        Assert.Equal(NativeResourceMutationResult.Success, await run.LinkAsync(phone));
        // The tablet's unlink is the last change of all, but reaches the server first.
        Assert.Equal(NativeResourceMutationResult.Success, await run.UnlinkAsync(tablet));
        await tablet.SyncAsync();

        phone.Online = true;
        await run.SettleAsync();

        await run.AssertLinkedEverywhereAsync(false);
    }

    /// <summary>One learner on two devices, one word and the resource it is linked to.</summary>
    private sealed class Run : IAsyncDisposable
    {
        private readonly SyncSimulationTests.Server _server;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"links-{Guid.NewGuid():N}");

        private Run(SyncSimulationTests.Server server, string owner) => (_server, Owner) = (server, owner);

        public string Owner { get; }
        public string Resource { get; private set; } = string.Empty;
        public string Word { get; private set; } = string.Empty;
        public List<SimulatedDevice> Devices { get; } = [];

        public static async Task<Run> StartAsync(SyncSimulationTests.Server server)
        {
            var run = new Run(server, Guid.NewGuid().ToString());
            var words = await server.SeedLearnerAsync(run.Owner, 3);
            run.Word = words[0];
            await using (var db = server.Harness.NewContext())
                run.Resource = await db.ResourceVocabularyMappings.AsNoTracking()
                    .Where(m => m.VocabularyWordId == run.Word).Select(m => m.ResourceId).SingleAsync();
            run.Devices.Add(server.Device("phone", run.Owner, run._folder));
            run.Devices.Add(server.Device("tablet", run.Owner, run._folder));
            foreach (var device in run.Devices)
                await device.SyncAsync();
            return run;
        }

        public Task<NativeResourceMutationResult> LinkAsync(SimulatedDevice device) =>
            device.Library().AttachVocabularyAsync(Owner, Resource, Word, "Korean", default);

        public Task<NativeResourceMutationResult> UnlinkAsync(SimulatedDevice device) =>
            device.Library().RemoveVocabularyAsync(Owner, Resource, Word, default);

        public async Task SettleAsync()
        {
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in Devices)
                {
                    var result = await device.SyncAsync();
                    moved += result is null ? 0 : result.Pushed + result.Refused + result.Pulled;
                }
                if (moved == 0)
                    return;
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
            }
        }

        public async Task AssertLinkedEverywhereAsync(bool linked)
        {
            await using (var db = _server.Harness.NewContext())
                Assert.Equal(linked ? 1 : 0, await db.ResourceVocabularyMappings.AsNoTracking()
                    .CountAsync(m => m.ResourceId == Resource && m.VocabularyWordId == Word));
            foreach (var device in Devices)
            {
                var held = await device.QueryAsync(
                    "SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                    r => r.GetString(0), ("@r", Resource), ("@w", Word));
                Assert.True(held.Count == (linked ? 1 : 0),
                    $"{device.Name} holds {held.Count} links where the server holds {(linked ? 1 : 0)}.");
                Assert.Equal(0, await device.PendingAsync());
            }
        }

        public ValueTask DisposeAsync()
        {
            foreach (var device in Devices)
                device.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
