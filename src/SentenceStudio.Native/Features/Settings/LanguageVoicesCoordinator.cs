using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>The automation IDs of the voice rows of the Languages page, the same on every native head.</summary>
public static class NativeLanguageVoicesAccess
{
    /// <summary>A language's voice picker: "native.settings.language.voice.korean".</summary>
    public static string Voice(string language) =>
        "native.settings.language.voice." + language.Trim().ToLowerInvariant().Replace(' ', '-');

    /// <summary>The row shown while the language's voices are being read.</summary>
    public static string Loading(string language) => Voice(language) + ".loading";

    /// <summary>The line under the picker when the voices could not be read.</summary>
    public static string Error(string language) => Voice(language) + ".error";
}

/// <summary>
/// The speech voice of one language on the Languages page. <paramref name="NamesLanguage"/>:
/// the row's title says which language the voice is for, because the page is not showing that
/// language by itself. <paramref name="Options"/> is empty until the voices were read, and
/// when they could not be (<paramref name="ErrorKey"/>).
/// </summary>
internal sealed record LanguageVoiceRow(
    string Language, bool NamesLanguage, string Selected,
    ImmutableArray<NativeQuizVoiceOption> Options, bool IsLoading, string? ErrorKey)
{
    internal const string VoiceKey = "Settings_VoiceLabel";
    internal const string VoiceForKey = "LanguageSettings_VoiceFor";
    internal const string CurrentVoiceKey = "NativeSettings_CurrentVoice";

    /// <summary>"Voice", or "Voice for English" when the page shows more than that language.</summary>
    internal string Title(Func<string, string> text) => NamesLanguage
        ? string.Format(CultureInfo.CurrentCulture, text(VoiceForKey), LanguageSettingsView.LanguageName(Language, text))
        : text(VoiceKey);

    /// <summary>
    /// The picker's choices: the voices read, and the voice in use first when it is not among
    /// them (not read yet, or no longer offered), so the picker always shows what is in use.
    /// </summary>
    internal IReadOnlyList<LanguageSettingsOption> Choices(Func<string, string> text)
    {
        var choices = Options.Select(option => new LanguageSettingsOption(option.Id, option.Name)).ToList();
        if (Selected.Length > 0 && choices.All(choice => choice.Value != Selected))
            choices.Insert(0, new(Selected, text(CurrentVoiceKey)));
        return choices;
    }
}

/// <summary>The voice rows of the Languages page for the scope shown; none without the learner's settings.</summary>
internal sealed record LanguageVoicesState(IReadOnlyList<LanguageVoiceRow> Rows)
{
    internal static LanguageVoicesState None { get; } = new([]);
}

/// <summary>
/// The voices of the Languages page (docs/settings-by-language.md, "Native heads: quiz and
/// voice"). A voice belongs to one language. With a study language shown the page has that
/// language's voice; with All languages it has the native language's, which speaks the
/// native-language prompts; a learner of one language has both. A choice is the learner's row,
/// stored through <see cref="LanguageSettingsCoordinator.SetVoiceAsync"/>.
/// </summary>
internal sealed class LanguageVoicesCoordinator : IDisposable
{
    private sealed record Loaded(ImmutableArray<NativeQuizVoiceOption> Options, string? ErrorKey);

    private readonly object _gate = new();
    private readonly LanguageSettingsCoordinator _language;
    private readonly NativeQuizSettings _quiz;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Loaded> _voices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _loading = new(StringComparer.Ordinal);
    private string? _owner;
    private CancellationTokenSource? _lifetime;
    private long _generation;
    private bool _disposed;

    internal LanguageVoicesCoordinator(
        LanguageSettingsCoordinator language, NativeQuizSettings quiz, ILogger<LanguageVoicesCoordinator> logger)
    {
        _language = language;
        _quiz = quiz;
        _logger = logger;
        _language.Changed += OnLanguageChanged;
    }

    /// <summary>A list of voices arrived, or could not be read.</summary>
    internal event Action? Changed;

    /// <summary>
    /// The languages whose voice the page shows for <paramref name="scope"/> (null: All
    /// languages), among those the app has voices for.
    /// </summary>
    internal static IReadOnlyList<string> Languages(LearnerSettingsOverview overview, string? scope)
    {
        var native = LearnerProfileOptions.NormalizeLanguage(overview.NativeLanguage);
        IEnumerable<string?> shown = overview.Languages.Count > 1
            ? [scope ?? native]
            : [overview.Languages.Count == 1 ? overview.Languages[0] : overview.StudiedLanguage, native];
        return [.. shown.Where(language => language is not null && NativeQuizSettings.Languages.Contains(language))
            .Select(language => language!).Distinct(StringComparer.Ordinal)];
    }

    internal LanguageVoicesState State
    {
        get
        {
            var language = _language.State;
            if (language is not { Phase: LanguageSettingsPhase.Ready, Overview: { } overview })
                return LanguageVoicesState.None;
            lock (_gate)
            {
                if (_disposed || _owner is not { } owner)
                    return LanguageVoicesState.None;
                var names = overview.Languages.Count <= 1 || language.Scope is null;
                var rows = new List<LanguageVoiceRow>();
                foreach (var shown in Languages(overview, language.Scope))
                {
                    // What the device speaks with: the learner's row, or the language's default.
                    if (_quiz.Read(owner, shown) is not { } device)
                        continue;
                    var loaded = _voices.GetValueOrDefault(shown);
                    rows.Add(new(shown, names, device.VoiceId, loaded?.Options ?? [],
                        loaded is null, loaded?.ErrorKey));
                }
                return new(rows);
            }
        }
    }

    /// <summary>
    /// The page was opened by <paramref name="owner"/>: the voices of the rows shown are read,
    /// and a list that could not be read is asked for again.
    /// </summary>
    internal void Open(string owner)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            if (_owner != owner)
            {
                ForgetLocked();
                _owner = owner;
                _lifetime = new();
            }
            foreach (var failed in _voices.Where(pair => pair.Value.ErrorKey is not null).Select(pair => pair.Key).ToArray())
                _voices.Remove(failed);
        }
        LoadShown();
        Changed?.Invoke();
    }

    /// <summary>
    /// The learner chose a voice for a language the page shows. Nothing is stored for another
    /// language, or for the voice already in use.
    /// </summary>
    internal Task<LanguageSettingsSaveResult> SetAsync(
        string language, string voiceId, CancellationToken cancellationToken = default)
    {
        var shown = State.Rows.FirstOrDefault(row => row.Language == language);
        if (shown is null || string.IsNullOrWhiteSpace(voiceId))
            return Task.FromResult(default(LanguageSettingsSaveResult));
        if (shown.Selected == voiceId)
            return Task.FromResult(new LanguageSettingsSaveResult(false, false) { AlreadyShown = true });
        return _language.SetVoiceAsync(language, voiceId, cancellationToken);
    }

    /// <summary>Completes when no list of voices is being read.</summary>
    internal async Task WhenLoadedAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate)
                running = [.. _loading.Values];
            if (running.Length == 0)
                return;
            await Task.WhenAll(running);
        }
    }

    internal void Close()
    {
        lock (_gate)
            ForgetLocked();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            ForgetLocked();
        }
        _language.Changed -= OnLanguageChanged;
    }

    // The scope moved, or the settings arrived: the rows shown may be other languages now.
    private void OnLanguageChanged() => LoadShown();

    private void LoadShown()
    {
        var language = _language.State;
        if (language is not { Phase: LanguageSettingsPhase.Ready, Overview: { } overview })
            return;
        lock (_gate)
        {
            if (_disposed || _owner is not { } owner || _lifetime is not { } lifetime)
                return;
            var generation = _generation;
            var token = lifetime.Token;
            foreach (var shown in Languages(overview, language.Scope))
            {
                if (_voices.ContainsKey(shown) || _loading.ContainsKey(shown))
                    continue;
                // On the thread pool, so the read never starts under this lock.
                _loading[shown] = Task.Run(() => LoadAsync(owner, shown, generation, token), CancellationToken.None);
            }
        }
    }

    private async Task LoadAsync(string owner, string language, long generation, CancellationToken cancellationToken)
    {
        Loaded loaded;
        try
        {
            var read = await _quiz.GetAsync(owner, language, cancellationToken);
            // Null: the owner is no longer the one signed in, and the rows are not shown.
            loaded = new(read?.VoiceOptions ?? [], read is null ? NativeText.ConnectionError : read.ErrorKey);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            loaded = new([], null);
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "The voices of a language could not be read.");
            loaded = new([], NativeText.ConnectionError);
        }
        lock (_gate)
        {
            if (generation != _generation || _owner != owner)
                return;
            _loading.Remove(language);
            if (cancellationToken.IsCancellationRequested)
                return;
            _voices[language] = loaded;
        }
        Changed?.Invoke();
    }

    private void ForgetLocked()
    {
        ++_generation;
        _owner = null;
        _voices.Clear();
        _loading.Clear();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }
}
