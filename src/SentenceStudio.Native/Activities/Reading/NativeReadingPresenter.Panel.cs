using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

// The word panel's own parts (context, stage, "Hear it", the visit's lookups) and the line and
// paragraph translations. Translations are asked for when the learner asks and kept for the
// visit only; nothing here is stored.
public sealed partial class NativeReadingPresenter
{
    /// <summary>How many sentences one translation request carries.</summary>
    public const int TranslationBatch = 30;

    private readonly List<NativeReadingWordPanel> _recentLookups = [];
    private readonly HashSet<int> _visibleTranslations = [];
    private readonly HashSet<int> _translating = [];
    private readonly HashSet<int> _failedTranslations = [];
    private string?[] _sentenceTranslations = [];
    private int _translatable;
    private LearningMode? _learningMode;

    /// <summary>A line's or a paragraph's own toggle: shows its translation, asking for it the first time.</summary>
    public async Task<NativeReadingState> ToggleBlockTranslationAsync(
        int blockIndex, CancellationToken cancellationToken = default)
    {
        string userId;
        List<int> wanted;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out userId))
                return State;
            lock (_sync)
            {
                if (_phase != NativePhase.Ready || blockIndex < 0 || blockIndex >= _layout.Blocks.Length
                    || _layout.Blocks[blockIndex].SentenceCount == 0)
                    return PublishState();
                if (_visibleTranslations.Remove(blockIndex))
                {
                    _failedTranslations.Remove(blockIndex);
                    wanted = [];
                }
                else
                {
                    _visibleTranslations.Add(blockIndex);
                    wanted = ClaimUntranslated([blockIndex]);
                }
                _blocksStale = true;
            }
            Publish();
        }
        finally
        {
            _gate.Release();
        }
        await TranslateAsync(userId, wanted, cancellationToken);
        return await SettledStateAsync();
    }

    /// <summary>The header control: shows every translation, or hides them all when all are shown.</summary>
    public async Task<NativeReadingState> ToggleAllTranslationsAsync(CancellationToken cancellationToken = default)
    {
        string userId;
        List<int> wanted;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out userId))
                return State;
            lock (_sync)
            {
                if (_phase != NativePhase.Ready || _translatable == 0)
                    return PublishState();
                if (_visibleTranslations.Count == _translatable)
                {
                    _visibleTranslations.Clear();
                    _failedTranslations.Clear();
                    wanted = [];
                }
                else
                {
                    var all = new List<int>(_translatable);
                    for (var index = 0; index < _layout.Blocks.Length; index++)
                        if (_layout.Blocks[index].SentenceCount > 0)
                        {
                            _visibleTranslations.Add(index);
                            all.Add(index);
                        }
                    wanted = ClaimUntranslated(all);
                }
                _blocksStale = true;
            }
            Publish();
        }
        finally
        {
            _gate.Release();
        }
        await TranslateAsync(userId, wanted, cancellationToken);
        return await SettledStateAsync();
    }

    /// <summary>
    /// The blocks among <paramref name="blocks"/> that still need a request, marked as asked for
    /// so a second tap does not ask again. Called under the lock.
    /// </summary>
    private List<int> ClaimUntranslated(List<int> blocks)
    {
        var wanted = new List<int>();
        foreach (var block in blocks)
        {
            if (IsTranslated(block) || !_translating.Add(block))
                continue;
            _failedTranslations.Remove(block);
            wanted.Add(block);
        }
        return wanted;
    }

    private bool IsTranslated(int block)
    {
        var entry = _layout.Blocks[block];
        for (var index = entry.FirstSentence; index < entry.FirstSentence + entry.SentenceCount; index++)
            if (_sentenceTranslations[index] is null)
                return false;
        return true;
    }

    private async Task TranslateAsync(string userId, List<int> blocks, CancellationToken cancellationToken)
    {
        var next = 0;
        while (next < blocks.Count)
        {
            // Whole blocks, up to the batch size, so a long text arrives part by part.
            var batch = new List<int>();
            var indexes = new List<int>();
            while (next < blocks.Count && (batch.Count == 0 || indexes.Count < TranslationBatch))
            {
                var entry = _layout.Blocks[blocks[next]];
                batch.Add(blocks[next++]);
                for (var index = entry.FirstSentence; index < entry.FirstSentence + entry.SentenceCount; index++)
                    indexes.Add(index);
            }
            Dictionary<int, string>? translated = null;
            try
            {
                if (ai is null)
                    _logger.LogWarning("Reading has no AI gateway; translations are unavailable.");
                else
                {
                    string? source;
                    lock (_sync)
                        source = _resource?.Language;
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken, _lifetime.Token);
                    var sentences = indexes.Select(index => _sentenceTexts[index]).ToList();
                    var reply = await ai.SendPromptAsync<BulkTranslationResponse>(userId,
                        TranslationPrompt(sentences, source, _nativeLanguage), linked.Token);
                    translated = Match(indexes, sentences, reply);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _lifetime.IsCancellationRequested)
            {
                lock (_sync)
                    foreach (var block in blocks)
                        _translating.Remove(block);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reading could not translate {Count} sentences.", indexes.Count);
            }
            lock (_sync)
            {
                // Another owner's text is never filled in; the request was theirs to see.
                if (translated is not null && owner.IsActive(userId) && !_exited)
                    foreach (var (index, text) in translated)
                        _sentenceTranslations[index] = text;
                foreach (var block in batch)
                {
                    _translating.Remove(block);
                    if (!IsTranslated(block))
                        _failedTranslations.Add(block);
                }
                _blocksStale = true;
            }
            Publish();
        }
    }

    /// <summary>
    /// The reply's translations by sentence: by the sentence's own text, or by position when the
    /// reply has one answer per sentence but did not return the text exactly.
    /// </summary>
    internal static Dictionary<int, string> Match(
        IReadOnlyList<int> indexes, IReadOnlyList<string> sentences, BulkTranslationResponse? reply)
    {
        var result = new Dictionary<int, string>();
        var pairs = reply?.Translations;
        if (pairs is null || pairs.Count == 0)
            return result;
        var byText = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in pairs)
            if (Usable(pair.NativeLanguageTerm) && !string.IsNullOrWhiteSpace(pair.TargetLanguageTerm))
                byText.TryAdd(pair.TargetLanguageTerm.Trim(), pair.NativeLanguageTerm.Trim());
        for (var position = 0; position < indexes.Count; position++)
        {
            if (byText.TryGetValue(sentences[position], out var text))
                result[indexes[position]] = text;
            else if (pairs.Count == indexes.Count && Usable(pairs[position].NativeLanguageTerm))
                result[indexes[position]] = pairs[position].NativeLanguageTerm.Trim();
        }
        return result;

        static bool Usable(string? translation) =>
            !string.IsNullOrWhiteSpace(translation)
            && !translation.Contains("[unknown]", StringComparison.OrdinalIgnoreCase);
    }

    internal static string TranslationPrompt(
        IReadOnlyList<string> sentences, string? sourceLanguage, string nativeLanguage)
    {
        var from = string.IsNullOrWhiteSpace(sourceLanguage) ? "target-language" : sourceLanguage.Trim();
        var prompt = new StringBuilder();
        prompt.Append("Translate each of these ").Append(from).Append(" sentences into ")
            .Append(nativeLanguage).AppendLine(" for a language learner who is reading the text.");
        prompt.AppendLine("They are consecutive sentences of one text: translate each in that context, "
            + "naturally and faithfully, one translation per sentence.");
        prompt.AppendLine("Give every sentence back exactly as it is written here, with its translation, in the same order.");
        prompt.AppendLine();
        prompt.AppendLine("Sentences:");
        foreach (var sentence in sentences)
            prompt.Append("- ").AppendLine(sentence);
        return prompt.ToString();
    }

    /// <summary>"Hear it": the panel's word in the learner's voice, from the cache the vocabulary audio uses.</summary>
    public async Task<NativeReadingState> HearWordAsync(CancellationToken cancellationToken = default)
    {
        string word;
        string language;
        long lookup;
        TimestampedAudioManager? pause = null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out _))
                return State;
            lock (_sync)
            {
                if (_phase != NativePhase.Ready || media is null
                    || _panel is not { CanHear: true, IsSpeaking: false } panel)
                    return PublishState();
                word = panel.Word;
                lookup = _lookup;
                language = SpokenLanguage();
                if (_playing)
                {
                    // The passage stops for the word; Play goes on from the same line.
                    pause = _audio;
                    _playing = false;
                }
                _panel = panel with { IsSpeaking = true };
            }
            pause?.Pause();
            Publish();
        }
        finally
        {
            _gate.Release();
        }

        var played = false;
        var cancelled = false;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            played = await media.PlayPromptAsync(word, language, linked.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _lifetime.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reading could not play a word.");
        }
        lock (_sync)
        {
            // A later tap or Close replaced the panel: nothing of this word is left to update.
            if (lookup == _lookup && _panel is { IsSpeaking: true } current)
            {
                _panel = current with { IsSpeaking = false };
                if (!played && !cancelled && !_exited)
                    _notice = NativeMessage.Error(NativeReadingText.CouldNotPlayWord);
            }
        }
        Publish();
        return await SettledStateAsync();
    }

    /// <summary>The voice language for a word of the passage: Korean for Hangul, as the passage audio.</summary>
    private string SpokenLanguage() =>
        PassageLanguageTag(_resource?.Language, _resource?.Transcript) == "ko-KR" ? "Korean"
        : string.IsNullOrWhiteSpace(_resource?.Language) ? "Korean" : _resource.Language.Trim();

    /// <summary>"Looked up this session": shows that word again, without looking it up again.</summary>
    public Task<NativeReadingState> SelectLookupAsync(int position, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            lock (_sync)
            {
                if (position < 0 || position >= _recentLookups.Count)
                    return Task.CompletedTask;
                _lookup++;
                media?.StopPlayback();
                _panel = _recentLookups[position] with { IsSaving = false, IsSpeaking = false };
            }
            return Task.CompletedTask;
        }, cancellationToken);

    private NativeReadingWordPanel Panel(
        NativeReadingToken token, string word, string definition, bool translating, bool inVocabulary) =>
        new(word, definition, translating, inVocabulary, IsSaving: false)
        {
            TokenId = token.Id,
            ContextSentence = token.SentenceIndex,
            Context = token.SentenceIndex >= 0 && token.SentenceIndex < _sentenceTexts.Count
                ? _sentenceTexts[token.SentenceIndex] : string.Empty,
            CanHear = media is not null,
        };

    /// <summary>Puts a shown word first in the visit's lookups, once. Called under the lock.</summary>
    private void Remember(NativeReadingWordPanel panel)
    {
        _recentLookups.RemoveAll(entry => string.Equals(entry.Word, panel.Word, StringComparison.Ordinal));
        _recentLookups.Insert(0, panel with { IsSaving = false, IsSpeaking = false, ContextTranslation = string.Empty });
        if (_recentLookups.Count > MaximumLookups)
            _recentLookups.RemoveRange(MaximumLookups, _recentLookups.Count - MaximumLookups);
    }

    /// <summary>
    /// The stage the Study screen counts the word at. Null when it cannot be read: the panel then
    /// shows the word as the learner's without a stage.
    /// </summary>
    private async Task<VocabularyStage?> StageAsync(string userId, string wordId, CancellationToken cancellationToken)
    {
        if (progress is null)
            return null;
        try
        {
            var row = (await progress.GetByWordIdsForUserAsync([wordId], userId)).FirstOrDefault();
            if (row is null)
                return VocabularyStage.New;
            _learningMode ??= await progress.GetLearningModeAsync(userId, cancellationToken);
            return VocabularyKnownRule.StageOf(_learningMode.Value, row.VerificationState, row.MasteryScore,
                row.ProductionInStreak, row.TotalAttempts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Reading could not read a word's stage.");
            return null;
        }
    }

    private async Task<string> NativeLanguageAsync(string userId, CancellationToken cancellationToken)
    {
        if (profiles is null)
            return "English";
        var profile = await profiles.GetByIdAsync(userId, cancellationToken);
        return profile is not null && profile.Id == userId && !string.IsNullOrWhiteSpace(profile.NativeLanguage)
            ? profile.NativeLanguage.Trim() : "English";
    }

    /// <summary>The short label of the translations control ("EN"), from the learner's own language.</summary>
    public static string LanguageCode(string? language) => language?.Trim() switch
    {
        "Korean" => "KO",
        "French" => "FR",
        "German" => "DE",
        "Spanish" => "ES",
        "Japanese" => "JA",
        "Chinese" => "ZH",
        _ => "EN",
    };

    /// <summary>The blocks as drawn, rebuilt only when the layout or a translation changed. Called under the lock.</summary>
    private ImmutableArray<NativeReadingBlock> Blocks()
    {
        if (!_blocksStale)
            return _blocks;
        var blocks = ImmutableArray.CreateBuilder<NativeReadingBlock>(_layout.Blocks.Length);
        for (var index = 0; index < _layout.Blocks.Length; index++)
        {
            var entry = _layout.Blocks[index];
            blocks.Add(new(index, entry.Kind, entry.Label, entry.FirstSentence, entry.SentenceCount,
                entry.FirstUnit, entry.UnitCount, entry.IsQuote, TranslationOf(index)));
        }
        _blocks = blocks.MoveToImmutable();
        _blocksStale = false;
        return _blocks;
    }

    private NativeReadingTranslation? TranslationOf(int block)
    {
        if (!_visibleTranslations.Contains(block))
            return null;
        if (!IsTranslated(block))
            return new(_failedTranslations.Contains(block)
                ? NativeReadingTranslationStatus.Failed : NativeReadingTranslationStatus.Loading);
        var entry = _layout.Blocks[block];
        return new(NativeReadingTranslationStatus.Shown, string.Join(' ',
            _sentenceTranslations.Skip(entry.FirstSentence).Take(entry.SentenceCount)));
    }
}
