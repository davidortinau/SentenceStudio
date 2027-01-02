using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.WordPlaces;

/// <summary>
/// The finder for Korean. A token of the text is a word when the whole token is that word and endings or
/// particles from closed lists (<see cref="KoreanWordForms"/>): a verb or adjective in the spellings its
/// stem class gives it (<see cref="KoreanFormRules"/>), a noun with particles that fit its last sound.
/// </summary>
/// <remarks>
/// When a token could be several words, the longest is meant (공부하다 before 공부); two of one length are
/// both left out, also when the second is only a common word the learner does not have
/// (<see cref="KoreanLookAlikes"/>). A stem or noun of one syllable is held to narrower lists.
/// </remarks>
internal sealed class KoreanWordPlaceFinder : WordPlaceFinder
{
    /// <param name="Word">The learner's word; null for one that is never found itself and only keeps another from being sure.</param>
    /// <param name="Stem">The word without 다, or the noun: what "longer" compares.</param>
    /// <param name="Ending">What follows <paramref name="Stem"/>'s spelling; null for a noun.</param>
    /// <param name="Before">The words of a phrase before its last one.</param>
    private sealed record Entry(WordToFind? Word, string Stem, KoreanEnding? Ending, string[] Before, bool IsLemma,
        bool OnlyExact = false, bool IsLearners = false)
    {
        public bool IsPhrase => Before.Length > 0;
    }

    private readonly Dictionary<string, List<Entry>> _bySpelling = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _isEmpty;
    private int _longest;

    public KoreanWordPlaceFinder(IEnumerable<WordToFind> words)
    {
        words = words.ToList();
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words)
        {
            if (word.PartOfSpeech == VocabularyPartOfSpeech.Particle)
                continue;
            if (Add(word, word.Term, isLemma: false) is { } dictionary)
                owned.Add(dictionary);
            if (word.Lemma is { Length: > 0 } && !string.Equals(word.Term?.Trim(), word.Lemma.Trim(), StringComparison.Ordinal))
                Add(word, word.Lemma, isLemma: true);
        }
        _isEmpty = !_bySpelling.Values.Any(entries => entries.Exists(entry => entry.Word is not null));
        if (_isEmpty)
            return;
        foreach (var rival in KoreanLookAlikes.Rivals)
            if (!owned.Contains(rival) && Read(rival, VocabularyPartOfSpeech.Verb, null) is { } read)
                AddForms(null, read, KoreanPredicateKind.Verb, [], isLemma: false, isLearners: false);
    }

    protected override bool IsEmpty => _isEmpty;

    /// <summary>Puts a term in the index; returns it when it is a verb or adjective in dictionary form.</summary>
    private string? Add(WordToFind word, string? stored, bool isLemma)
    {
        if (Searchable(stored) is not { } term)
            return null;
        var tokens = new List<Token>();
        Tokenize(term, tokens);
        if (tokens.Count == 0)
            return null;
        var parts = tokens.Select(token => token.In(term).ToString()).ToArray();
        var last = parts[^1];
        var before = parts[..^1];
        if (before.Length == 0 && KoreanLookAlikes.IsBound(last, word.Meaning,
            word.PartOfSpeech == VocabularyPartOfSpeech.Verb || word.Lemma?.Trim().EndsWith('다') == true))
            return null;
        // A word with several meanings is not found, and is still one that another's form could be.
        var meant = before.Length > 0 || KoreanLookAlikes.HasOneMeaning(last, word.Meaning) ? word : null;
        if (IsPredicate(last, before.Length > 0, word) is { } kind)
        {
            if (Read(last, word.PartOfSpeech, word.Meaning) is { } read)
                AddForms(meant, read, kind, before, isLemma, isLearners: true);
            else
                // The class of the stem is not known, so only the spelling every class keeps is safe.
                Put(last[..^1], new(meant, last[..^1], KoreanEnding.Plain, before, isLemma, IsLearners: true));
            return before.Length == 0 ? last : null;
        }
        if (before.Length == 0 && last.Length == 1 && word.PartOfSpeech == VocabularyPartOfSpeech.Counter)
            return null;
        Put(last, new(meant, last, null, before, isLemma, IsLearners: true, OnlyExact: word.PartOfSpeech is VocabularyPartOfSpeech.Verb
            or VocabularyPartOfSpeech.Adjective or VocabularyPartOfSpeech.Adverb or VocabularyPartOfSpeech.Expression));
        return null;
    }

    private static KoreanPredicateKind? IsPredicate(string last, bool isPhrase, WordToFind word)
    {
        if (!KoreanPredicateMatcher.IsDictionaryForm(last))
            return null;
        switch (word.PartOfSpeech)
        {
            case VocabularyPartOfSpeech.Verb: return KoreanPredicateKind.Verb;
            case VocabularyPartOfSpeech.Adjective: return KoreanPredicateKind.Adjective;
            case VocabularyPartOfSpeech.Noun or VocabularyPartOfSpeech.Adverb or VocabularyPartOfSpeech.Counter: return null;
        }
        if (KoreanFormRules.KindOf(null, word.Meaning) is { } said)
            return said;
        return isPhrase || !KoreanLookAlikes.NounsInDa.Contains(last) ? KoreanPredicateKind.Unknown : null;
    }

    private static KoreanPredicate? Read(string dictionary, VocabularyPartOfSpeech? partOfSpeech, string? meaning) =>
        KoreanFormRules.Read(dictionary, null, partOfSpeech == VocabularyPartOfSpeech.Adjective
            ? VocabularyPartOfSpeechTokens.Adjective : VocabularyPartOfSpeechTokens.Verb, meaning);

    private void AddForms(WordToFind? word, KoreanPredicate read, KoreanPredicateKind kind, string[] before, bool isLemma,
        bool isLearners)
    {
        foreach (var (spelling, ending) in KoreanWordForms.Of(read, kind))
            Put(spelling, new(word, read.Stem, ending, before, isLemma, IsLearners: isLearners));
    }

    private void Put(string spelling, Entry entry)
    {
        _longest = Math.Max(_longest, spelling.Length);
        if (!_bySpelling.TryGetValue(spelling, out var entries))
            _bySpelling[spelling] = entries = [];
        entries.Add(entry);
    }

    protected override void Match(string text, List<Token> tokens, List<(string WordId, int Start, int Length)> found)
    {
        var lookup = _bySpelling.GetAlternateLookup<ReadOnlySpan<char>>();
        var single = new List<(Entry Entry, int Length)>();
        var phrases = new List<(Entry Entry, int Start, int Length)>();
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index].In(text);
            var previous = index > 0 ? tokens[index - 1].In(text) : [];
            var beforePrevious = index > 1 ? tokens[index - 2].In(text) : [];
            var next = index + 1 < tokens.Count ? tokens[index + 1].In(text) : [];
            single.Clear();
            phrases.Clear();
            for (var length = Math.Min(token.Length, _longest); length > 0; length--)
            {
                if (!lookup.TryGetValue(token[..length], out var entries))
                    continue;
                foreach (var entry in entries)
                    if (entry.IsPhrase)
                    {
                        if (Ends(entry, token, length) && !IsOtherRyeo(entry, token, next) && StartOfPhrase(text, tokens, index, entry) is { } start)
                            phrases.Add((entry, start, tokens[index].Start + FormLength(entry, token, length) - start));
                    }
                    else if (Ends(entry, token, length) && IsSure(entry, token, previous, beforePrevious, next))
                        single.Add((IsUnclear(entry, token, previous) ? entry with { Word = null, IsLearners = true } : entry,
                            FormLength(entry, token, length)));
            }
            if (single.Count > 0)
                Choose(single, token, previous, next, tokens[index].Start, found);
            foreach (var same in phrases.GroupBy(phrase => (phrase.Start, phrase.Entry.Stem)))
                if (same.All(phrase => AreOneWord(phrase.Entry.Word!, same.First().Entry.Word!)))
                    found.AddRange(same.Select(phrase => (phrase.Entry.Word!.Id, phrase.Start, phrase.Length)));
        }
    }

    /// <summary>A verb or adjective is shown with its ending, a noun without its particle.</summary>
    private static int FormLength(Entry entry, ReadOnlySpan<char> token, int spelling) =>
        entry.Ending is null ? spelling : token.Length;

    /// <summary>Whether all of the token after the spelling is something that follows such a word.</summary>
    private static bool Ends(Entry entry, ReadOnlySpan<char> token, int spelling)
    {
        var rest = token[spelling..];
        if (entry.Ending is { } ending)
            return KoreanWordForms.IsEnding(ending, rest);
        if (rest.IsEmpty)
            return true;
        if (entry.OnlyExact)
            return rest is "요";
        return KoreanWordForms.IsParticle(token[spelling - 1], rest, shortNoun: spelling == 1 && !entry.IsPhrase)
            || spelling > 1 && KoreanWordForms.MakesVerb(rest) && !KoreanLookAlikes.OtherWithHada.Contains(entry.Stem);
    }

    /// <summary>A bare 려 that no 하다 follows, which is another verb's: 내려 놓다, 돌려 주다.</summary>
    private static bool IsOtherRyeo(Entry entry, ReadOnlySpan<char> token, ReadOnlySpan<char> next) =>
        entry.Ending == KoreanEnding.Eu && token[^1] == '려' && !KoreanLookAlikes.IsAboutTo(token, next);

    private static int? StartOfPhrase(string text, List<Token> tokens, int last, Entry entry)
    {
        var first = last - entry.Before.Length;
        if (first < 0)
            return null;
        for (var part = 0; part < entry.Before.Length; part++)
        {
            var token = tokens[first + part].In(text);
            var word = entry.Before[part];
            if (!tokens[first + part + 1].FollowsPrevious || !token.StartsWith(word, StringComparison.OrdinalIgnoreCase)
                || token.Length > word.Length && (KoreanLookAlikes.StandsAlone(word, entry.Stem)
                    || !KoreanWordForms.IsParticle(word[^1], token[word.Length..], shortNoun: false)))
                return null;
        }
        return tokens[first].Start;
    }

    /// <summary>
    /// Whether the token is this word's spelling in a use that is not surely its own (길이, 신을; the 주다 of
    /// 숨겨 주세요). It is not found, and no other word is either.
    /// </summary>
    private static bool IsUnclear(Entry entry, ReadOnlySpan<char> token, ReadOnlySpan<char> previous) => entry.Ending is null
        ? entry.Stem.Length < token.Length && KoreanLookAlikes.IsAnotherWord(token)
        : KoreanLookAlikes.IsGoingOrThin(entry.Stem, token) || KoreanLookAlikes.IsHelping(entry.Stem, entry.Word?.Meaning, token, previous);

    /// <summary>What a short stem or noun must also meet, since with an ending it is so often another word.</summary>
    private static bool IsSure(Entry entry, ReadOnlySpan<char> token, ReadOnlySpan<char> previous,
        ReadOnlySpan<char> beforePrevious, ReadOnlySpan<char> next)
    {
        if (entry.Ending is not { } ending)
        {
            if (entry.Stem is "말" && previous.Length > 0 && previous[^1] is '월' or '년' or '주' or '기')
                return false;
            if (KoreanLookAlikes.IsWearing(entry.Stem, token, previous) && !entry.OnlyExact)
                return false;
            return entry.Stem.Length < token.Length || entry.OnlyExact || !KoreanLookAlikes.OnlyWithParticle.Contains(entry.Stem);
        }
        if (KoreanLookAlikes.IsDont(entry.Stem, previous) || KoreanLookAlikes.IsCommonerWord(entry.Stem, token, previous)
            || IsOtherRyeo(entry, token, next))
            return false;
        if (KoreanLookAlikes.SaysPredicate(token, previous, next))
            return true;
        if (KoreanLookAlikes.IsAnotherPredicate(token))
            return false;
        if (entry.Stem.Length > 1)
            return true;
        if (token.Length == 1 || KoreanLookAlikes.CouldBeNoun(token))
            return KoreanLookAlikes.ShortForms.Contains(token.ToString())
                || ending == KoreanEnding.Nieun && KoreanLookAlikes.FollowsModifier(next)
                || ending == KoreanEnding.Rieul && KoreanLookAlikes.FollowsFuture(next);
        if (entry.Stem is "듣" && ending is KoreanEnding.Vowel or KoreanEnding.Past && KoreanLookAlikes.IsDeulda(token, previous, beforePrevious, next))
            return false;
        // After a vowel, ㄴ, ㄹ, ㅁ or ㅇ these make nouns and other words: 가지, 사기, 하나, 감기.
        return KoreanFormRules.FinalOf(entry.Stem[0]) is not (0 or 4 or 8 or 16 or 21)
            || token[1..] is not ("지" or "게" or "기" or "나" or "자" or "니" or "라" or "든" or "냐") && token[1] != '기';
    }

    private static void Choose(List<(Entry Entry, int Length)> could, ReadOnlySpan<char> token, ReadOnlySpan<char> previous,
        ReadOnlySpan<char> next, int start, List<(string WordId, int Start, int Length)> found)
    {
        // 사고 싶어요: what follows says that the token is the verb, whatever nouns look like it.
        if (KoreanLookAlikes.SaysPredicate(token, previous, next) && could.Exists(one => one.Entry.Ending is not null))
            could.RemoveAll(one => one.Entry.Ending is null);
        if (could.Exists(one => one.Entry is { Word: not null, IsLemma: false }))
            could.RemoveAll(one => one.Entry.IsLemma);
        var longest = could.Max(one => one.Entry.Stem.Length);
        could.RemoveAll(one => one.Entry.Stem.Length < longest);
        if (could.Find(one => one.Entry.Word is not null).Entry is not { Word: { } meant } chosen)
            return;
        foreach (var (other, _) in could)
            if (other.Word is null
                ? other.Ending is null || other.IsLearners || other.Stem != chosen.Stem && !KoreanLookAlikes.IsCommoner(chosen.Stem, other.Stem)
                : !AreOneWord(meant, other.Word))
                return;
        foreach (var (word, length) in could)
            if (word.Word is not null)
                found.Add((word.Word.Id, start, length));
    }
}
