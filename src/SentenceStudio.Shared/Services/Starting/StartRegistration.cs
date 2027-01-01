using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Starting;

public static class StartRegistration
{
    /// <summary>
    /// The start with the draft in the device's preferences. Call it with the stores, and after a head's own
    /// <see cref="IStartDraftStore"/>, <see cref="IStartConfirmation"/> or <see cref="IStarterWordWriter"/>.
    /// </summary>
    /// <param name="deviceLanguage">The language of the device; by default the one .NET started with.</param>
    /// <param name="text">The app's texts; by default those of the app's language.</param>
    public static IServiceCollection AddStart(this IServiceCollection services,
        Func<IServiceProvider, string?>? deviceLanguage = null, Func<IServiceProvider, Func<string, string>>? text = null)
    {
        services.TryAddSingleton<IStartDraftStore, PreferencesStartDraftStore>();
        services.TryAddSingleton<IStarterWordWriter, StarterWordWriter>();
        services.AddTransient(sp => new StartPresenter(
            sp.GetRequiredService<IStartDraftStore>(), sp.GetRequiredService<IStartStore>(),
            sp.GetRequiredService<IStartConfirmation>(), sp.GetRequiredService<IStarterWordWriter>(),
            text?.Invoke(sp) ?? (key => LocalizationManager.Instance.GetString(key)),
            () => deviceLanguage is null ? CultureInfo.InstalledUICulture.Name : deviceLanguage(sp),
            sp.GetRequiredService<ILogger<StartPresenter>>()));
        return services;
    }
}

/// <summary>The starter words of the shared pages' own request.</summary>
public sealed class StarterWordWriter(ILearningResourceAppStore resources) : IStarterWordWriter
{
    public async Task<IReadOnlyList<VocabularyWord>> WriteAsync(
        string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default) =>
        await resources.GenerateStarterVocabularyAsync(nativeLanguage, targetLanguage, cancellationToken);
}

/// <summary>The web reads the server itself: a failed read throws and is not an empty account.</summary>
public sealed class ServerStartConfirmation : IStartConfirmation
{
    public Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default) => Task.FromResult(true);
}
