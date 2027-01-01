using System.Collections.Concurrent;
using System.Globalization;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Services.Starting;

public enum IntroducedTab { Study, Library, Settings, Sam }

/// <summary>One card on a tab's page, beside its content; "Got it" removes it on every device.</summary>
public sealed record TabIntroduction(IntroducedTab Tab, string Title, string Body, string Button);

/// <summary>
/// The first tap of a tab gives a short introduction, once, to accounts made since it exists (docs/moeum.md,
/// "Milestone 7"). A client reads which ones are open when it signs in and after a sync.
/// </summary>
public static class TabIntroductions
{
    // Above this the Library's card no longer speaks of first words.
    private const int FirstWords = 50;

    // "Got it" is being stored: a page that reads meanwhile would find the card still there.
    private static readonly ConcurrentDictionary<(string Owner, IntroducedTab Tab), bool> PutAway = new();

    /// <summary>The tabs whose card is still to be shown; none without an owner or when the account is older.</summary>
    public static async Task<IReadOnlySet<IntroducedTab>> OpenAsync(
        IUserProfileStore profiles, string? owner, CancellationToken cancellationToken = default)
    {
        var putAway = Enum.GetValues<IntroducedTab>().Where(tab => PutAway.ContainsKey((owner ?? string.Empty, tab))).ToArray();
        if (string.IsNullOrWhiteSpace(owner)
            || await profiles.GetByIdAsync(owner, cancellationToken) is not { } profile || !StartDefaults.IsNew(profile.CreatedAt)
            || await profiles.GetLanguageSettingsAsync(owner, cancellationToken) is not { } settings)
            return new HashSet<IntroducedTab>();
        return Enum.GetValues<IntroducedTab>()
            .Where(tab => settings.Own.Own(LearnerSettings.AllLanguages, SettingName(tab)) != LearnerSettings.Yes)
            .Where(tab => tab != IntroducedTab.Settings || StillGuessed(settings)).Except(putAway).ToHashSet();
    }

    /// <summary>"Got it". False when it could not be stored: the card then comes back.</summary>
    public static async Task<bool> GotItAsync(
        IUserProfileStore profiles, string? owner, IntroducedTab tab, CancellationToken cancellationToken = default)
    {
        var key = (owner ?? string.Empty, tab);
        PutAway[key] = true;
        try
        {
            return await profiles.SetLanguageSettingAsync(owner, LearnerSettings.AllLanguages, SettingName(tab), LearnerSettings.Yes, cancellationToken);
        }
        finally
        {
            PutAway.TryRemove(key, out _);
        }
    }

    /// <param name="library">The Library's mountain by source, for its card; the other tabs do not read it.</param>
    public static TabIntroduction Card(IntroducedTab tab, Func<string, string> text, Mountain? library = null)
    {
        var (title, body) = tab switch
        {
            IntroducedTab.Study => (text("Intro_StudyTitle"), text("Intro_StudyBody")),
            IntroducedTab.Library => (LibraryTitle(text, library?.Met ?? 0),
                text(library is { Met: <= FirstWords } && library.Sources.Any(source => StartWords.Places.Contains(source.Source))
                    ? "Intro_LibraryBody" : "Intro_LibraryBodyStarter")),
            IntroducedTab.Settings => (text("Intro_SettingsTitle"), string.Format(CultureInfo.CurrentCulture,
                text("Intro_SettingsBody"), StartDefaults.SessionMinutes, StartDefaults.Level)),
            IntroducedTab.Sam => (text("Intro_SamTitle"), text("Intro_SamBody")),
            _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, "Not a tab with an introduction."),
        };
        return new(tab, title, body, text("Intro_GotIt"));
    }

    internal static string SettingName(IntroducedTab tab) => tab switch
    {
        IntroducedTab.Study => LearnerSettings.IntroStudy,
        IntroducedTab.Library => LearnerSettings.IntroLibrary,
        IntroducedTab.Settings => LearnerSettings.IntroSettings,
        IntroducedTab.Sam => LearnerSettings.IntroSam,
        _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, "Not a tab with an introduction."),
    };

    private static string LibraryTitle(Func<string, string> text, int words) => words switch
    {
        1 => text("Intro_LibraryTitleOne"),
        > 1 and <= FirstWords => string.Format(CultureInfo.CurrentCulture, text("Intro_LibraryTitle"), words),
        _ => text("Mountain_Title"),
    };

    // The card says what was guessed, so it is not needed by someone who has changed it.
    private static bool StillGuessed(LearnerSettingsOverview settings) =>
        settings.Studied is { } studied && studied.SessionMinutes == StartDefaults.SessionMinutes
        && studied.CurrentCefr == StartDefaults.Level;
}
