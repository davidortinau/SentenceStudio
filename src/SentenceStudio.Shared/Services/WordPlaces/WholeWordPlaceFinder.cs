using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.WordPlaces;

/// <summary>
/// The finder for every language but Korean: whole words, whatever their case, and terms of several words
/// that stand together. An inflected form is found only when it is the term or the lemma. A language
/// written without spaces has no whole words, so next to nothing is found in it.
/// </summary>
internal sealed class WholeWordPlaceFinder : WordPlaceFinder
{
    private sealed record Entry(WordToFind Word, string Term, string[] Parts, bool IsLemma);

    private readonly Dictionary<string, List<Entry>> _byFirst = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _elides;

    public WholeWordPlaceFinder(IEnumerable<WordToFind> words, string? language)
    {
        var key = language?.Trim().ToLowerInvariant();
        _elides = key is "french" or "italian" or "catalan";
        string[] articles = key switch
        {
            "german" => ["der", "die", "das", "ein", "eine", "sich"],
            "french" => ["le", "la", "les", "un", "une", "des", "l", "se"],
            "spanish" => ["el", "la", "los", "las", "un", "una"],
            "italian" => ["il", "lo", "la", "i", "gli", "le", "un", "una", "uno", "l"],
            "portuguese" => ["o", "a", "os", "as", "um", "uma"],
            "dutch" => ["de", "het", "een"],
            "english" => ["the", "a", "an", "to"],
            _ => [],
        };
        foreach (var word in words)
        {
            if (word.PartOfSpeech == VocabularyPartOfSpeech.Particle)
                continue;
            Add(word, word.Term, articles, isLemma: false);
            if (!string.Equals(word.Term?.Trim(), word.Lemma?.Trim(), StringComparison.OrdinalIgnoreCase))
                Add(word, word.Lemma, articles, isLemma: true);
        }
    }

    protected override bool IsEmpty => _byFirst.Count == 0;

    private void Add(WordToFind word, string? term, string[] articles, bool isLemma)
    {
        if (Searchable(term) is not { } text)
            return;
        var tokens = new List<Token>();
        Tokenize(text, tokens);
        var parts = tokens.Select(token => token.In(text).ToString()).ToArray();
        // A stored article says the gender; the text has the one of the case, or none.
        if (parts.Length > 1 && articles.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
            parts = parts[1..];
        if (parts.Length == 0 || parts.Length == 1 && parts[0].Length < 2)
            return;
        if (!_byFirst.TryGetValue(parts[0], out var entries))
            _byFirst[parts[0]] = entries = [];
        entries.Add(new(word, string.Join(' ', parts), parts, isLemma));
    }

    /// <summary>An apostrophe inside a word is part of it (don't), but for an elided article (l'homme).</summary>
    protected override bool IsInWord(string text, int index)
    {
        if (base.IsInWord(text, index))
            return true;
        if (text[index] is not ('\'' or '’') || index == 0 || index + 1 == text.Length
            || !char.IsLetter(text[index - 1]) || !char.IsLetter(text[index + 1]))
            return false;
        if (!_elides)
            return true;
        var start = index;
        while (start > 0 && char.IsLetter(text[start - 1]))
            start--;
        return index - start > 2;
    }

    protected override void Match(string text, List<Token> tokens, List<(string WordId, int Start, int Length)> found)
    {
        var lookup = _byFirst.GetAlternateLookup<ReadOnlySpan<char>>();
        var here = new List<Entry>();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (!lookup.TryGetValue(tokens[index].In(text), out var entries))
                continue;
            here.Clear();
            foreach (var entry in entries)
                if (Stands(text, tokens, index, entry))
                    here.Add(entry);
            foreach (var group in here.GroupBy(entry => entry.Parts.Length))
            {
                var length = tokens[index + group.Key - 1].End - tokens[index].Start;
                var terms = group.Where(entry => !entry.IsLemma).ToList();
                var meant = terms.Count > 0 ? terms : group.ToList();
                // German tells essen from Essen by the capital.
                var spelled = meant.Where(entry => text.AsSpan(tokens[index].Start, length).SequenceEqual(entry.Term)).ToList();
                if (spelled.Count > 0)
                    meant = spelled;
                if (meant.TrueForAll(entry => AreOneWord(entry.Word, meant[0].Word)))
                    found.AddRange(meant.Select(entry => (entry.Word.Id, tokens[index].Start, length)));
            }
        }
    }

    private static bool Stands(string text, List<Token> tokens, int first, Entry entry)
    {
        if (first + entry.Parts.Length > tokens.Count)
            return false;
        for (var part = 1; part < entry.Parts.Length; part++)
            if (!tokens[first + part].FollowsPrevious
                || !tokens[first + part].In(text).Equals(entry.Parts[part], StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }
}
