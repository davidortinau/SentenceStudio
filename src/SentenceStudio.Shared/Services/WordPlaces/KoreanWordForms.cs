using System.Collections.Frozen;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Services.WordPlaces;

/// <summary>The kinds of ending, by the spelling of the stem they follow.</summary>
internal enum KoreanEnding
{
    /// <summary>고, 지만, 겠어요: the stem as it is.</summary>
    Plain,
    /// <summary>네요, 나요: the stem, without its ㄹ.</summary>
    Nasal,
    /// <summary>는, 는데: verbs, 있다 and 없다; the stem without its ㄹ.</summary>
    Neun,
    /// <summary>는다: verbs with a final consonant.</summary>
    NeunDa,
    /// <summary>다고, 답니다: adjectives.</summary>
    DaQuote,
    /// <summary>습니다.</summary>
    Seumnida,
    /// <summary>After the ㅂ the stem took: 니다.</summary>
    Bieup,
    /// <summary>면, 려고: with 으 after a consonant.</summary>
    Eu,
    /// <summary>니까, 세요: with 으 after a consonant, without ㄹ.</summary>
    EuWithoutRieul,
    /// <summary>After the ㄴ of a modifier: nothing, or 지, 데.</summary>
    Nieun,
    /// <summary>After the ㄴ of a verb's plain form: 다, 다고.</summary>
    NieunDa,
    /// <summary>After ㄹ: nothing, or 게요, 까요.</summary>
    Rieul,
    /// <summary>요, 서, 도 after 아/어, and 주다, 보다 written to it.</summary>
    Vowel,
    /// <summary>지다 after an adjective's 아/어.</summary>
    Became,
    /// <summary>After 았/었.</summary>
    Past,
}

/// <summary>What may follow a word in a Korean token, as closed lists: a token is a form only when all of it is.</summary>
internal static class KoreanWordForms
{
    /// <summary>What follows 았/었 and 겠.</summary>
    private static readonly string[] AfterPast = Split(
        "다 다가 다가도 다고 다고요 다는 다면 다니 다며 던 던데 던데요 던가 던가요 던지 더니 더라 더라고 더라고요 더라도 "
        + "어 어요 어도 어야 어야죠 어서 습니다 습니까 습니다만 지 지만 지요 죠 고 고요 고서 네 네요 는데 는데요 는데도 는지 는지도 "
        + "을 을까 을까요 을지 을지도 을걸 을걸요 으면 으면서 으니 으니까 으니까요 으며 으나 거든 거든요 거나 잖아 잖아요 구나 군 군요 "
        + "나 나요 냐 냐고 니 기 기에 기는 기도 대 대요 답니다 음 음에도 었어요 었다 었는데 었던 겠다 겠어요 겠네요 겠지 겠지만 겠죠");

    private static readonly string[] PlainEndings =
    [
        .. Split("고 고요 고서 고는 고도 고있어요 고있다 고싶어요 지 지만 지요 죠 지는 지도 지를 질 게 게끔 거나 거든 거든요 거니와 "
            + "기 기가 기는 기도 기를 기에 기에는 기로 기만 기까지 기보다 기위해 기때문에 던 던데 던데요 던가요 더니 더라 더라고 더라고요 "
            + "더라도 더군요 다 다가 다가도 자 자고 자마자 자면 잖아 잖아요 도록 든지 든 듯 듯이 구나 군 군요"),
        .. AfterPast.Select(ending => "겠" + ending),
    ];

    private static readonly string[] HonorificEndings =
    [
        .. Split("세요 셔 셔서 셔요 신 신다 신다고 실 실까요 실래요 실게요 십니다 십니까 십시오 시는 시는데 시면 시고 시지 시지만 시네요 "
            + "시나요 시던 시죠 시니까 시기 시려고"),
        .. AfterPast.Select(ending => "셨" + ending), .. AfterPast.Select(ending => "시겠" + ending),
    ];

    private static readonly string[] VowelEndings =
    [
        .. Split("요 서 서요 서는 서도 서야 도 도요 야 야지 야지요 야죠 야만 야해요 라 다가"), string.Empty,
        .. AfterPast.Select(ending => "야겠" + ending),
    ];

    private static readonly FrozenSet<string>[] Endings = BuildEndings();

    /// <summary>Every form of 하다 and of 되다, which make a verb of a noun (공부해요, 시작됐어요).</summary>
    private static readonly FrozenSet<string> VerbOfNoun =
        FormsOf("하다").Concat(FormsOf("되다")).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> VerbOfNounLookup =
        VerbOfNoun.GetAlternateLookup<ReadOnlySpan<char>>();

    private enum After { Any, Consonant, Vowel, VowelOrRieul, ConsonantNotRieul }

    private static readonly FrozenDictionary<string, After> Particles = BuildParticles();

    private static readonly FrozenDictionary<string, After>.AlternateLookup<ReadOnlySpan<char>> ParticleLookup =
        Particles.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>
    /// The particles a noun of one syllable may take. After it the others too often make another word
    /// (하나, 개인, 사고).
    /// </summary>
    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> ShortNounParticles = Split(
        "이 가 을 를 은 는 도 만 의 에 에서 에게 한테 와 과 로 으로 부터 까지 보다 처럼 만큼 마다 밖에 하고 이랑 랑 에는 에도 에서는 에서도 "
        + "에만 만이 으로는 로는 이에요 예요 입니다 인데 인데요 들 들이 들을 들은 들도 들과 들의 들에게").ToFrozenSet(StringComparer.Ordinal)
        .GetAlternateLookup<ReadOnlySpan<char>>();

    public static bool IsEnding(KoreanEnding kind, ReadOnlySpan<char> rest) =>
        Endings[(int)kind].GetAlternateLookup<ReadOnlySpan<char>>().Contains(rest);

    public static bool MakesVerb(ReadOnlySpan<char> rest) => VerbOfNounLookup.Contains(rest);

    /// <summary>
    /// Whether <paramref name="rest"/> is what a noun ending in <paramref name="last"/> takes: one or more
    /// particles, or 이다, in the spelling that follows such a noun (학교를, 집을; 나이 is not 나 + 이).
    /// </summary>
    public static bool IsParticle(char last, ReadOnlySpan<char> rest, bool shortNoun)
    {
        if (!ParticleLookup.TryGetValue(rest, out var after) || shortNoun && !ShortNounParticles.Contains(rest))
            return false;
        return KoreanFormRules.FinalOf(last) is not { } final || after switch
        {
            After.Consonant => final != 0,
            After.Vowel => final == 0,
            After.VowelOrRieul => final is 0 or 8,
            After.ConsonantNotRieul => final is not (0 or 8),
            _ => true,
        };
    }

    /// <summary>The spellings a predicate's stem has in a text, each with the kind of ending that follows it.</summary>
    public static IEnumerable<(string Spelling, KoreanEnding Ending)> Of(KoreanPredicate word, KoreanPredicateKind kind)
    {
        var made = KoreanFormRules.SpellingsOf(word);
        var verb = kind != KoreanPredicateKind.Adjective;
        var adjective = kind != KoreanPredicateKind.Verb;
        yield return (word.Stem, KoreanEnding.Plain);
        yield return (made.WithoutRieul, KoreanEnding.Nasal);
        if (verb || word.IsExistential)
            yield return (made.WithoutRieul, KoreanEnding.Neun);
        if (adjective || word.IsExistential)
            yield return (word.Stem, KoreanEnding.DaQuote);
        if (made.Bieup is null)
        {
            yield return (word.Stem, KoreanEnding.Seumnida);
            if (verb && !word.IsExistential)
                yield return (word.Stem, KoreanEnding.NeunDa);
        }
        else
        {
            yield return (made.Bieup, KoreanEnding.Bieup);
            if (verb)
                yield return (made.Nieun, KoreanEnding.NieunDa);
        }
        yield return (made.Eu, KoreanEnding.Eu);
        yield return (made.EuWithoutRieul, KoreanEnding.EuWithoutRieul);
        if (!word.IsExistential)
            yield return (made.Nieun, KoreanEnding.Nieun);
        yield return (made.Rieul, KoreanEnding.Rieul);
        foreach (var vowel in new[] { made.Vowel, made.Open })
        {
            if (vowel is null)
                continue;
            if (verb)
                yield return (vowel, KoreanEnding.Vowel);
            if (adjective)
                yield return (vowel, KoreanEnding.Became);
        }
        yield return (made.Past, KoreanEnding.Past);
        if (made.OpenPast is not null)
            yield return (made.OpenPast, KoreanEnding.Past);
    }

    private static FrozenSet<string>[] BuildEndings()
    {
        var sets = new FrozenSet<string>[Enum.GetValues<KoreanEnding>().Length];
        void Set(KoreanEnding kind, IEnumerable<string> endings) => sets[(int)kind] = endings.ToFrozenSet(StringComparer.Ordinal);
        Set(KoreanEnding.Plain, PlainEndings);
        Set(KoreanEnding.Nasal, Split("네 네요 나 나요 냐 냐고 니"));
        Set(KoreanEnding.Neun, Split("는 는데 는데요 는데도 는지 는지도 는가 는구나 는군 는군요 는걸 는걸요 는대로 는게 는거 는것"));
        Set(KoreanEnding.NeunDa, Split("는다 는다고 는다고요 는다는 는다면 는다며 는대 는대요 는답니다"));
        Set(KoreanEnding.DaQuote, Split("다고 다고요 다는 다면 다니 다며 대 대요 답니다"));
        Set(KoreanEnding.Seumnida, Split("습니다 습니까 습니다만 습니다 소"));
        Set(KoreanEnding.Bieup, Split("니다 니까 니다만 시다"));
        Set(KoreanEnding.Eu, Split("면 면요 면서 면서도 러 려 려고 려고요 려면 려는 려던 려다 며 므로"));
        Set(KoreanEnding.EuWithoutRieul, [.. HonorificEndings, .. Split("니까 니까요 니 라고 라고요 라는 라니")]);
        Set(KoreanEnding.Nieun, [string.Empty, .. Split("데 데요 데도 지 지도 가 가요 걸 걸요 거예요 거야")]);
        Set(KoreanEnding.NieunDa, Split("다 다고 다고요 다는 다면 다며 대 대요 답니다"));
        Set(KoreanEnding.Rieul, [string.Empty, .. Split("까 까요 까봐 게 게요 래 래요 지 지도 지라도 수록 걸 걸요 뿐 거예요 거에요 거야 겁니다 텐데 텐데요")]);
        Set(KoreanEnding.Past, AfterPast);
        sets[(int)KoreanEnding.Vowel] = sets[(int)KoreanEnding.Became] = VowelEndings.ToFrozenSet(StringComparer.Ordinal);
        // 주다 and 보다 are often written to the verb before them (도와줘요, 가봤어요), 지다 always to an
        // adjective (추워졌어요). 지다 after a verb mostly makes another word: 떨어지다, 벌어지다, 가지다.
        var helpers = FormsOf("주다", sets).Concat(FormsOf("보다", sets)).ToArray();
        var became = FormsOf("지다", sets).ToArray();
        Set(KoreanEnding.Vowel, [.. VowelEndings, .. helpers]);
        Set(KoreanEnding.Became, [.. VowelEndings, .. became]);
        return sets;
    }

    private static IEnumerable<string> FormsOf(string dictionary, FrozenSet<string>[]? endings = null)
    {
        var word = KoreanFormRules.Read(dictionary, null, "verb", null)!;
        return Of(word, KoreanPredicateKind.Verb)
            .SelectMany(form => (endings ?? Endings)[(int)form.Ending].Select(ending => form.Spelling + ending));
    }

    private static FrozenDictionary<string, After> BuildParticles()
    {
        var all = new Dictionary<string, After>(StringComparer.Ordinal);
        void Add(After after, string particles)
        {
            foreach (var particle in Split(particles))
                all.TryAdd(particle, after);
        }
        Add(After.Consonant, "이 을 은 과 과의 과는 과도 이랑 이나 이라도 이든지 이란 이라는 이라고 이요 이야 이에요 이예요 이라");
        Add(After.Vowel, "가 를 는 와 와의 와는 와도 랑 나 라도 든지 란 라는 라고 요 야 예요 에요 지만 죠 니까 라서 네요 잖아요");
        Add(After.ConsonantNotRieul, "으로 으로는 으로도 으로만 으로의 으로부터 으로서 으로써 으로요");
        Add(After.VowelOrRieul, "로 로는 로도 로만 로의 로부터 로서 로써 로요");
        Add(After.Any, "도 만 의 에 에서 에게 에게서 한테 한테서 께 께서 부터 까지 조차 마저 밖에 보다 처럼 같이 만큼 마다 대로 하고 뿐 뿐만 "
            + "에다 에다가 만이 만은 만을 만의 만으로 도요 만요 보다는 보다도 처럼은 처럼요 하고는 밖에는 까지는 까지도 까지만 까지의 까지요 "
            + "부터는 부터가 부터의 부터요 마다의 뿐이다 뿐이에요 뿐입니다 뿐인데 "
            + "입니다 입니까 인데 인데요 인데도 이고 이지만 이지요 이죠 이니까 이라서 이라면 이면 이네요 이잖아요 인가요 인지 이거든요 이다 일까요 이며");
        foreach (var place in Split("에 에서 에게 에게서 한테 한테서 께 께서"))
            Add(After.Any, string.Join(' ', Split("는 도 만 만은 만이 의 요 까지 부터 보다 보다는 나 라도 서만").Select(more => place + more)));
        foreach (var ending in AfterPast)
        {
            all.TryAdd("이었" + ending, After.Consonant);
            all.TryAdd("였" + ending, After.Vowel);
        }
        // 들 ends in ㄹ, so it takes what follows a consonant, and 로.
        foreach (var (particle, after) in all.ToArray())
            if (after is not (After.Vowel or After.ConsonantNotRieul))
                all.TryAdd("들" + particle, After.Any);
        all.TryAdd("들", After.Any);
        return all.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static string[] Split(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
