using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

public sealed class DeviceActivityTablesRegistrationTests
{
    [Fact]
    public async Task The_device_registration_replaces_every_ef_default_and_resolves_without_an_ef_context()
    {
        using var db = new DeviceTestDatabase();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db.Databases);
        services.AddSingleton<IUserScopeProvider>(db.Scope);
        services.AddSingleton<SentenceStudio.Abstractions.IPreferencesService>(new NativeSliceFixture.ScratchPreferences());
        services.AddSingleton(sp => new NativePendingWrites().UsePersistentStore(
            sp.GetRequiredService<SentenceStudio.Abstractions.IPreferencesService>()));
        services.AddSingleton<IUserProfileStore>(sp => new SentenceStudio.Native.Device.Stores.DeviceUserProfileStore(
            db.Databases, db.Scope, NullLogger<SentenceStudio.Native.Device.Stores.DeviceUserProfileStore>.Instance));
        services.AddSingleton<DeviceHistoryWriter>();
        services.AddSingleton<INumberItemGenerator, KoreanNumberItemGenerator>();
        services.AddSingleton<INumberAnswerGrader, KoreanNumberAnswerGrader>();
        services.AddNativeActivityTableDefaults();
        services.AddDeviceActivityTableStores();
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var resolved = scope.ServiceProvider;

        Assert.IsType<DeviceMinimalPairStore>(resolved.GetRequiredService<INativeMinimalPairStore>());
        Assert.IsType<DeviceDiaryStore>(resolved.GetRequiredService<INativeDiaryStore>());
        Assert.IsType<DeviceNumberDrillData>(resolved.GetRequiredService<INativeNumberDrillData>());
        Assert.IsType<DeviceNumberSessionService>(resolved.GetRequiredService<INumberSessionService>());
        Assert.IsType<DeviceStreamHistoryLog>(resolved.GetRequiredService<INativeStreamHistoryLog>());
        Assert.IsType<DeviceQuizSentenceCommitter>(resolved.GetRequiredService<INativeQuizSentenceCommitter>());
        Assert.Null(resolved.GetService<ApplicationDbContext>());

        // One call of each store, through the interface the presenter uses.
        await db.SeedLearnerAsync(DeviceTestDatabase.OwnerA, words: ["a", "b"]);
        var owner = DeviceTestDatabase.OwnerA;
        Assert.Equal(2, (await resolved.GetRequiredService<INativeMinimalPairStore>().ListWordsAsync(owner, default)).Count);
        Assert.Empty(await resolved.GetRequiredService<INativeDiaryStore>().ListAsync(owner, default));
        Assert.True(await resolved.GetRequiredService<INativeNumberDrillData>().IsKoreanLearnerAsync(owner, default));
        Assert.Empty(await resolved.GetRequiredService<INativeStreamHistoryLog>().GetAllAsync());
    }
}
