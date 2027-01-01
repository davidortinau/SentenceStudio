using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.Speech;
using SentenceStudio.Services.Theme;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The Settings page the WebApp and the MAUI heads both run, over real repositories on scratch
/// SQLite with two learners, and the rows its quiz and voice card stores.
/// </summary>
internal static class SettingsPageFixture
{
    public static Task<ActivityPageFixture> CreateAsync(Action<IServiceCollection>? more = null) =>
        ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IVoiceDiscoveryService>(new OfferedVoices());
            services.AddSingleton<IThemePreferenceStore, NothingStored>();
            services.AddSingleton<ThemeService>();
            services.AddSingleton<ReleaseNotesService>();
            services.AddSingleton<ITranscriptSentenceHarvestService>(
                ThrowingStub<ITranscriptSentenceHarvestService>.Create());
            services.AddSingleton<ICoachApiClient>(
                ThrowingStub<ICoachApiClient>.Create());
            services.AddSingleton<CoachWorkspaceState>();
            services.AddSingleton<CoachMemoryDirectory>();
            // The page loads its script module and reads the appearance cookie after rendering.
            services.AddSingleton<IJSRuntime>(new QuietBrowser());
            more?.Invoke(services);
        });

    /// <summary>Both learners study <paramref name="target"/>, and <paramref name="targets"/> when given.</summary>
    public static async Task StudyAsync(ActivityPageFixture fixture, string target, string? targets)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        foreach (var owner in new[] { ActivityPageFixture.OwnerA, ActivityPageFixture.OwnerB })
        {
            var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
            profile.TargetLanguage = target;
            profile.TargetLanguages = targets;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>The learner's stored settings, as (language, name, value), in that order.</summary>
    public static async Task<List<(string Language, string Name, string? Value)>> RowsOfAsync(
        ActivityPageFixture fixture, string owner)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearnerSettings.AsNoTracking().Where(row => row.UserProfileId == owner).ToListAsync();
        return rows.Select(row => (row.Language, row.Name, row.Value))
            .OrderBy(row => row.Language, StringComparer.Ordinal).ThenBy(row => row.Name, StringComparer.Ordinal).ToList();
    }

    private sealed class QuietBrowser : IJSRuntime, IJSObjectReference
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult(typeof(TValue) == typeof(IJSObjectReference) ? (TValue)(object)this : default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal sealed class NothingStored : IThemePreferenceStore
    {
        public bool TryLoad(out AppearanceSelection selection)
        {
            selection = AppearanceSelection.Default;
            return false;
        }

        public ValueTask<AppearanceSelection?> LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<AppearanceSelection?>(null);

        public ValueTask SaveAsync(AppearanceSelection selection, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}

/// <summary>The same voices offered for every language; "voice-one" and "voice-two" when none are given.</summary>
internal sealed class OfferedVoices(params string[] ids) : IVoiceDiscoveryService
{
    private readonly string[] _ids = ids.Length > 0 ? ids : ["voice-one", "voice-two"];

    /// <summary>The languages a list was asked for, in order.</summary>
    public List<string> Asked { get; } = [];

    public Task<List<VoiceInfo>> GetVoicesForLanguageAsync(string language, bool forceRefresh = false)
    {
        Asked.Add(language);
        return Task.FromResult(_ids.Select(id => new VoiceInfo { VoiceId = id, Name = id, Language = language }).ToList());
    }

    public string? GetLanguageCode(string language) => null;
    public IReadOnlyList<string> SupportedLanguages => ["Korean"];
    public void ClearCache() { }
}
