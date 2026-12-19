using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The signed-in learner's quiz and voice settings for the shared pages
/// (docs/settings-by-language.md, "Web and MAUI: quiz and voice"): every call names the active
/// learner and goes through <see cref="DeviceStudySettings"/>, the only writer of the
/// preferences the quiz and the speech code read. A page that reads those preferences calls
/// <see cref="ApplyAsync"/> first, so it sees the learner's rows for the language being studied
/// whatever changed them (another device, a sync, the Profile page).
/// </summary>
public sealed class LearnerDeviceSettings(
    DeviceStudySettings settings, IPreferencesService preferences, ILogger<LearnerDeviceSettings> logger)
{
    /// <summary>The signed-in learner; empty when there is none.</summary>
    public string Owner => preferences.Get(SentenceStudio.Services.ActiveProfile.PreferenceKey, string.Empty);

    /// <summary>
    /// Copies the learner's rows onto the preferences. False, logged and with the preferences
    /// left as they were, when there is no learner or the rows could not be read: the page
    /// still opens, on the values the device held.
    /// </summary>
    public Task<bool> ApplyAsync(CancellationToken cancellationToken = default) =>
        RunAsync(owner => settings.ApplyAsync(owner, cancellationToken), "applied");

    /// <summary>
    /// Stores a quiz setting for <paramref name="scope"/> (a study language, or null for All
    /// languages) and applies it; a null <paramref name="value"/> takes the language's own
    /// value away. False, logged, when it was not stored.
    /// </summary>
    public Task<bool> SetAsync(string? scope, string name, string? value, CancellationToken cancellationToken = default) =>
        RunAsync(owner => settings.SetAsync(owner, scope, name, value, cancellationToken), "saved");

    /// <summary>Stores the speech voice of one language and applies it. False, logged, when it was not stored.</summary>
    public Task<bool> SetVoiceAsync(string language, string? voiceId, CancellationToken cancellationToken = default) =>
        RunAsync(owner => settings.SetVoiceAsync(owner, language, voiceId, cancellationToken), "saved");

    private async Task<bool> RunAsync(Func<string, Task<bool>> run, string what)
    {
        var owner = Owner;
        if (owner.Length == 0)
        {
            logger.LogWarning("The quiz and voice settings were not {What}: no signed-in learner.", what);
            return false;
        }
        try
        {
            if (await run(owner))
                return true;
            logger.LogWarning("The quiz and voice settings were not {What}.", what);
        }
        // The database, or the web's preferences file, could not be reached.
        catch (Exception ex) when (ex is DbException or DbUpdateException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The quiz and voice settings could not be {What}.", what);
        }
        return false;
    }
}
