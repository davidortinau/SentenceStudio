using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Services.Starting;

/// <summary>What the start does not ask, and what it fills in from the device.</summary>
public static class StartDefaults
{
    /// <summary>
    /// The day of the release. An account made before it is never taken for new and never sees a tab's introduction.
    /// </summary>
    public static readonly DateTime NewAccountsFrom = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Whether an account made then is new: not one without a recorded date, which is the smallest there is.</summary>
    public static bool IsNew(DateTime createdAt) =>
        (createdAt.Kind == DateTimeKind.Local ? createdAt.ToUniversalTime() : createdAt) >= NewAccountsFrom;

    public const string Level = "A1";
    public const int SessionMinutes = 15;

    /// <summary>The language to explain in: the device's when the app lists it, else English.</summary>
    /// <param name="deviceCulture">The device's or the browser's language ("ko-KR").</param>
    public static string ExplainIn(string? deviceCulture) => deviceCulture?.Trim().Split('-', '_')[0].ToLowerInvariant() switch
    {
        "ko" => "Korean",
        "fr" => "French",
        "de" => "German",
        "es" => "Spanish",
        "ja" => "Japanese",
        "zh" => "Chinese",
        _ => "English",
    };

    /// <summary>The language to learn before the learner chooses: the first one listed that is not their own.</summary>
    public static string Learning(string explainIn) =>
        LearnerProfileOptions.TargetLanguages.First(language => language != explainIn);

    /// <summary>
    /// The account's name; when it has none, or only repeats the address, the part of the email before the @.
    /// Also the name to register with, since the start asks for none.
    /// </summary>
    public static string NameFor(string? accountName, string? email)
    {
        var (name, address) = (accountName?.Trim() ?? string.Empty, email?.Trim() ?? string.Empty);
        if (name.Length > 0 && !string.Equals(name, address, StringComparison.OrdinalIgnoreCase))
            return name;
        var at = address.IndexOf('@');
        return at > 0 ? address[..at] : address.Length > 0 ? address : name;
    }

    /// <summary>
    /// The profile's app language: the language things are explained in when the app is translated into it, else English.
    /// </summary>
    public static string DisplayLanguage(string explainIn) =>
        LearnerProfileOptions.InterfaceCultures.ContainsKey(explainIn) ? explainIn : "English";

    /// <summary>
    /// The culture of the start's own screens: the chosen language's when the app has it, else the device's
    /// when the app has that, else English.
    /// </summary>
    public static string InterfaceCulture(string explainIn, string? deviceCulture) =>
        LearnerProfileOptions.InterfaceCultures.TryGetValue(explainIn, out var chosen) ? chosen
        : LearnerProfileOptions.InterfaceCultures.TryGetValue(ExplainIn(deviceCulture), out var device) ? device
        : LearnerProfileOptions.DefaultInterfaceCulture;
}
