using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Data;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Api.Coach.Application;

/// <summary>The learner's languages as BCP-47 tags, resolved by the server.</summary>
public sealed record CoachLanguageProfile(string TargetLanguageTag, string DisplayLanguageTag, string NativeLanguageTag)
{
    /// <summary>The tag for one language role.</summary>
    public string Tag(CoachLanguageRole role) => role switch
    {
        CoachLanguageRole.Target => TargetLanguageTag,
        CoachLanguageRole.Native => NativeLanguageTag,
        _ => DisplayLanguageTag
    };

    /// <summary>The fallback used when a learner has no usable profile row.</summary>
    public static CoachLanguageProfile Default { get; } = new("en", "en", "en");

    /// <summary>
    /// True when the tag's language is <paramref name="language"/>: "ko" and "ko-KR" are Korean,
    /// "kok-IN" (Konkani) is not.
    /// </summary>
    /// <remarks>
    /// The one reading of "which language is this tag" for Sam's own copy. <see
    /// cref="CoachLanguageResolver.ToTag"/> keeps any stored value shaped like a tag, and the
    /// primary part may be three letters, so the first two letters alone do not say (issue 361).
    /// A missing or blank tag is no language.
    /// </remarks>
    /// <param name="tag">A BCP-47 tag, or null.</param>
    /// <param name="language">The primary language part to look for, such as "ko".</param>
    public static bool IsLanguage(string? tag, string language)
    {
        var trimmed = tag?.Trim();
        return trimmed is not null
            && trimmed.StartsWith(language, StringComparison.OrdinalIgnoreCase)
            && (trimmed.Length == language.Length || trimmed[language.Length] is '-' or '_');
    }
}

/// <summary>Resolves the learner's language tags for an answer.</summary>
public interface ICoachLanguageResolver
{
    Task<CoachLanguageProfile> ResolveAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Maps the learner's stored language names onto BCP-47 tags.
/// </summary>
/// <remarks>
/// <para>
/// The model never names a locale. It says which <see cref="CoachLanguageRole"/> a run of text
/// plays, and this turns that into the tag the client uses to choose a script, a font, and a
/// speech voice. An arbitrary model-supplied string in that position would be an unvalidated
/// value driving rendering and text-to-speech.
/// </para>
/// <para>
/// Korean resolves to <c>ko-KR</c> specifically, because the coach's Korean guidance is standard
/// South Korean neutral-polite usage and the voice selection should match it.
/// </para>
/// </remarks>
public sealed class CoachLanguageResolver : ICoachLanguageResolver
{
    private static readonly Dictionary<string, string> Tags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["korean"] = "ko-KR",
        ["ko"] = "ko-KR",
        ["english"] = "en-US",
        ["en"] = "en-US",
        ["japanese"] = "ja-JP",
        ["ja"] = "ja-JP",
        ["chinese"] = "zh-CN",
        ["mandarin"] = "zh-CN",
        ["zh"] = "zh-CN",
        ["spanish"] = "es-ES",
        ["es"] = "es-ES",
        ["french"] = "fr-FR",
        ["fr"] = "fr-FR",
        ["german"] = "de-DE",
        ["de"] = "de-DE",
        ["italian"] = "it-IT",
        ["portuguese"] = "pt-BR",
        ["russian"] = "ru-RU",
        ["vietnamese"] = "vi-VN",
        ["thai"] = "th-TH",
        ["arabic"] = "ar-SA",
        ["hindi"] = "hi-IN"
    };

    private readonly ApplicationDbContext _db;
    private readonly IUserScopeProvider _userScope;
    private readonly ILogger<CoachLanguageResolver> _logger;

    public CoachLanguageResolver(
        ApplicationDbContext db, IUserScopeProvider userScope, ILogger<CoachLanguageResolver>? logger = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _userScope = userScope ?? throw new ArgumentNullException(nameof(userScope));
        _logger = logger ?? NullLogger<CoachLanguageResolver>.Instance;
    }

    public async Task<CoachLanguageProfile> ResolveAsync(CancellationToken cancellationToken = default)
    {
        // The one read of the learner's languages and per-language settings, by the trusted
        // owner: no owner or no profile reads nothing and gets the fallback.
        var overview = await UserProfileRepository
            .GetLanguageSettingsAsync(_db, _userScope.UserProfileId, _logger, cancellationToken)
            .ConfigureAwait(false);

        if (overview is null)
        {
            return CoachLanguageProfile.Default;
        }

        var target = ToTag(overview.StudiedLanguage, CoachLanguageProfile.Default.TargetLanguageTag);
        var native = ToTag(overview.NativeLanguage, CoachLanguageProfile.Default.NativeLanguageTag);

        // The explanation is in the language the app shows now (docs/settings-by-language.md):
        // the app language of the language being studied, its own choice or the one for all
        // languages. A learner who has chosen neither is answered in their first language,
        // which the app itself may not be translated into. Never the language being studied
        // unless the learner chose to see the app in it.
        var chose = overview.Studied is { DisplayLanguageIsOwn: true }
            || !string.IsNullOrWhiteSpace(overview.ProfileDisplayLanguage);
        var display = chose ? ToTag(overview.InterfaceCulture, native) : native;

        return new CoachLanguageProfile(target, display, native);
    }

    /// <summary>Maps one stored language name onto a tag, falling back rather than guessing.</summary>
    public static string ToTag(string? languageName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(languageName))
        {
            return fallback;
        }

        var trimmed = languageName.Trim();
        if (Tags.TryGetValue(trimmed, out var tag))
        {
            return tag;
        }

        // A stored value that is already a tag ("ko-KR", "pt-BR") is kept as-is when it is
        // shaped like one. Anything else falls back rather than becoming a made-up locale.
        return IsWellFormedTag(trimmed) ? trimmed : fallback;
    }

    /// <summary>
    /// True when the value is shaped like a BCP-47 tag rather than a language name.
    /// </summary>
    /// <remarks>
    /// The primary subtag must be two or three letters, which is what separates "ko" and
    /// "pt-BR" from "Klingon". Without that rule any unrecognised single word would pass
    /// through as a locale and reach a client that uses it to choose a font and a voice.
    /// </remarks>
    private static bool IsWellFormedTag(string value)
    {
        if (value.Length is < 2 or > 12)
        {
            return false;
        }

        var parts = value.Split('-');
        if (parts.Length > 3)
        {
            return false;
        }

        if (parts[0].Length is < 2 or > 3)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (part.Length is < 2 or > 8)
            {
                return false;
            }

            foreach (var c in part)
            {
                if (!char.IsAsciiLetterOrDigit(c))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
