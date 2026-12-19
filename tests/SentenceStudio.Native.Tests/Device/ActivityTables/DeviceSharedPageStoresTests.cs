using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>The shared pages' activity stores, registered on a real device database with no EF context.</summary>
public sealed class DeviceSharedPageStoresTests
{
    private sealed class Pending : IDevicePendingWrites
    {
        public List<string> Marked { get; } = [];
        public void MarkPending(string owner) => Marked.Add(owner);
    }

    private sealed class NoWords : IDeviceLookupVocabularyWriter
    {
        public Task<ResourceVocabularyWriteStatus> AddWordAsync(string owner, string resourceId, string targetTerm,
            string nativeTerm, string? language, CancellationToken cancellationToken) =>
            Task.FromResult(ResourceVocabularyWriteStatus.NotFoundOrForbidden);
    }

    [Fact]
    public async Task Each_shared_store_resolves_to_the_device_implementation_and_writes_for_the_learner()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(DeviceTestDatabase.OwnerA, words: ["a-word", "b-word"]);
        var pending = new Pending();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db.Databases);
        services.AddSingleton<IUserScopeProvider>(db.Scope);
        services.AddSingleton<IDevicePendingWrites>(pending);
        services.AddSingleton<IDeviceLookupVocabularyWriter, NoWords>();
        services.AddSingleton(sp => new DeviceHistoryWriter(db.Databases, db.Scope,
            NullLogger<DeviceHistoryWriter>.Instance));
        services.AddDeviceSharedPageStores();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        var diary = provider.GetRequiredService<IDiaryEntryStore>();
        Assert.IsType<DeviceDiaryStore>(diary);
        await diary.UpsertAsync(new() { EntryDate = DateTime.UtcNow, Language = "Korean", Content = "hi" });
        Assert.Equal([DeviceTestDatabase.OwnerA], pending.Marked);

        Assert.IsType<DeviceMinimalPairStore>(provider.GetRequiredService<IMinimalPairStore>());
        Assert.IsType<DeviceMinimalPairStore>(provider.GetRequiredService<IMinimalPairSessionStore>());
        Assert.NotNull(await provider.GetRequiredService<IMinimalPairStore>()
            .CreatePairAsync(DeviceTestDatabase.OwnerA, "a-word", "b-word"));

        var activities = provider.GetRequiredService<IUserActivityStore>();
        Assert.IsType<SentenceStudio.Native.Device.Activities.DeviceUserActivityWriter>(activities);
        Assert.Equal(1, await activities.SaveAsync(new() { UserProfileId = DeviceTestDatabase.OwnerA, Activity = "Writing" }));
        Assert.Equal(-1, await activities.SaveAsync(new() { UserProfileId = DeviceTestDatabase.OwnerB, Activity = "Writing" }));
        Assert.Single(await db.QueryAsync(DeviceTestDatabase.OwnerA, "SELECT 1 FROM \"UserActivity\"", r => 1));

        var lookups = provider.GetRequiredService<IVocabularyLookupStore>();
        Assert.IsType<DeviceVocabularyLookupRepository>(lookups);
        Assert.Empty((await lookups.GetRecentAsync(DeviceTestDatabase.OwnerA)).Items);
    }
}
