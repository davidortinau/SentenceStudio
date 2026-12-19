using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Services.Numbers;

namespace SentenceStudio.Native;

/// <summary>
/// The EF build's stores behind the seams of the activities with their own tables (Minimal Pairs,
/// Diary, Number Drill, How Do You Say). The device build replaces each in
/// <see cref="Device.DeviceActivityTablesRegistration"/>. Transient or scoped because the EF
/// repositories behind them are scoped in some heads.
/// </summary>
internal static class NativeActivityTableRegistration
{
    internal static IServiceCollection AddNativeActivityTableDefaults(this IServiceCollection services)
    {
        services.TryAddTransient<INativeMinimalPairStore, NativeMinimalPairStore>();
        services.TryAddTransient<INativeDiaryStore, NativeDiaryStore>();
        services.TryAddTransient<INativeNumberDrillData, EfNativeNumberDrillData>();
        services.TryAddScoped<INumberSessionService>(sp => sp.GetRequiredService<NumberSessionService>());
        services.TryAddTransient<INativeStreamHistoryLog, EfNativeStreamHistoryLog>();
        return services;
    }
}
