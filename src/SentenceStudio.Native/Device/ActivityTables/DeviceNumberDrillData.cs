using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Numbers;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="INativeNumberDrillData"/> on the device build: the learner's target language from
/// the profile store, the reference content from the embedded seed (no seeding, the device
/// database holds none of it).
/// </summary>
public sealed class DeviceNumberDrillData(IUserProfileStore profiles) : INativeNumberDrillData
{
    public async Task<bool> IsKoreanLearnerAsync(string userId, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        return string.Equals(profile?.TargetLanguage, "Korean", StringComparison.OrdinalIgnoreCase);
    }

    public Task SeedAsync(string languageCode, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<NativeNumberChoice>> ListContextsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<NativeNumberChoice>>(
            [.. NumberReferenceContent.Load(NativeNumberDrillPresenter.LanguageCode).Contexts
                .Where(context => context.IsActive)
                .OrderBy(context => context.SortOrder)
                .Select(context => new NativeNumberChoice(context.Code, context.DisplayName))]);

    public Task<IReadOnlyList<(string Code, string DisplayName, int Phase)>> ListSubModesAsync(
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<(string Code, string DisplayName, int Phase)>>(
            [.. NumberReferenceContent.Load(NativeNumberDrillPresenter.LanguageCode).SubModes
                .Where(mode => mode.IsActive && mode.Phase <= 2)
                .Select(mode => (mode.Code, mode.DisplayName, mode.Phase))]);
}
