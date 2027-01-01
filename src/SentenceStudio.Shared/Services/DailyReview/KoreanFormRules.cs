using System.Collections.Frozen;
using System.Collections.Immutable;

namespace SentenceStudio.Services.DailyReview;

/// <summary>The endings Daily Review and Conjugation practise.</summary>
public enum KoreanForm
{
    /// <summary>아/어요</summary>
    PolitePresent,
    /// <summary>았/었어요</summary>
    PolitePast,
    /// <summary>(으)면</summary>
    If,
    /// <summary>고</summary>
    And,
    /// <summary>아/어서</summary>
    So,
    /// <summary>지만</summary>
    But,
    /// <summary>잖아요</summary>
    AsYouKnow,
    /// <summary>는 for a verb, (으)ㄴ for an adjective</summary>
    ModifierPresent,
    /// <summary>(으)ㄴ, verbs only</summary>
    ModifierPast,
    /// <summary>(으)ㄹ</summary>
    ModifierFuture,
    /// <summary>아/어졌어요, adjectives only</summary>
    Became,
}

/// <summary>How a stem changes before an ending.</summary>
public enum KoreanStemClass
{
    /// <summary>The stem keeps its spelling (먹다, 받다), or a vowel only merges (가다, 보다).</summary>
    Regular,
    /// <summary>하 becomes 해.</summary>
    Ha,
    /// <summary>ㅡ drops before 아/어 (쓰다, 바쁘다).</summary>
    EuDrops,
    /// <summary>ㄹ drops before ㄴ, ㅂ and ㅅ (만들다).</summary>
    RieulDrops,
    /// <summary>르 becomes ㄹ + 라/러 (모르다).</summary>
    Reu,
    /// <summary>ㅂ becomes 우 or 오 before a vowel (춥다, 돕다).</summary>
    Bieup,
    /// <summary>ㄷ becomes ㄹ before a vowel (듣다).</summary>
    Digeut,
    /// <summary>ㅅ drops before a vowel (낫다).</summary>
    Siot,
    /// <summary>ㅎ drops and 아/어 becomes ㅐ (그렇다, 빨갛다).</summary>
    Hieut,
}

public enum KoreanPredicateKind { Unknown, Verb, Adjective }

/// <summary>A verb or adjective the rules are sure of: what comes before it, its stem and its class.</summary>
public sealed record KoreanPredicate(
    string Dictionary, string Leading, string Stem, KoreanStemClass Class, KoreanPredicateKind Kind)
{
    /// <summary>있다 and 없다 (맛있다 too): 는 even as adjectives, and no 은.</summary>
    internal bool IsExistential => Stem[^1] is '있' or '없';
}

/// <summary>
/// Makes the conjugated forms of a Korean verb or adjective from written rules; never from AI
/// (docs/daily-review-plan.md, section 6). Spelling does not tell an irregular stem from a regular
/// one (듣다 and 받다, 돕다 and 입다), so those stems come from a reviewed list and a stem that is
/// not on it has no forms: <see cref="Read"/> returns null and the word gets no form steps.
/// </summary>
public static class KoreanFormRules
{
    private const char First = '가', Last = '힣';
    private const int Vowels = 21, Finals = 28;
    private const int A = 0, Ae = 1, Ya = 2, Yae = 3, Eo = 4, E = 5, Yeo = 6, O = 8, Wa = 9, Wae = 10, Oe = 11,
        U = 13, Wo = 14, Wi = 16, Eu = 18, Ui = 19, I = 20;
    private const int None = 0, Nieun = 4, DigeutFinal = 7, RieulFinal = 8, BieupFinal = 17, SiotFinal = 19,
        SsangSiot = 20, HieutFinal = 27;

    private static readonly FrozenSet<string> BieupIrregular = Set(
        "돕 곱 눕 줍 깁 덥 춥 맵 쉽 어렵 가깝 무겁 가볍 고맙 반갑 아름답 무섭 귀엽 더럽 뜨겁 차갑 두껍 어둡 즐겁 "
        + "외롭 그립 부럽 시끄럽 싱겁 새롭 해롭 괴롭 아깝 미끄럽 간지럽 부드럽 어지럽 가렵 밉 역겹 정겹 지겹 버겁 "
        + "우습 쑥스럽 까다롭 날카롭 평화롭 자유롭 향기롭 번거롭 너그럽 사납 안타깝 여쭙 서럽 두렵 흥겹 "
        + "무덥 손쉽 꽃답 정답 사람답 남자답 여자답 참답");
    private static readonly FrozenSet<string> BieupRegular = Set("입 잡 씹 뽑 접 업 집 좁 꼽 붙잡 손꼽 갈아입 차려입 뒤집 꼬집 수줍 비좁 사로잡 바로잡");
    private static readonly FrozenSet<string> DigeutIrregular = Set("듣 깨닫 싣 긷 붇 일컫 엿듣 알아듣 귀담아듣");
    private static readonly FrozenSet<string> DigeutRegular = Set("받 닫 믿 얻 쏟 뻗 곧 굳 돋 뜯 여닫");
    private static readonly FrozenSet<string> SiotIrregular = Set("낫 짓 붓 잇 긋 젓");
    private static readonly FrozenSet<string> SiotRegular = Set("웃 씻 벗 빗 빼앗 솟 비웃");
    private static readonly FrozenSet<string> HieutIrregular = Set("그렇 이렇 저렇 어떻 요렇 빨갛 파랗 노랗 까맣 하얗 커다랗 동그랗 기다랗 조그맣 높다랗");
    private static readonly FrozenSet<string> ReuIrregular = Set(
        "모르 부르 고르 흐르 빠르 다르 오르 자르 누르 기르 마르 바르 서두르 게으르 서투르 찌르 지르 타오르 떠오르 "
        + "가르 나르 조르 어지르 저지르 머무르 두르 무르 구르 배부르 올바르 남다르 문지르 앞지르 거스르 가로지르");
    private static readonly FrozenSet<string> ReuRegular = Set("따르 치르 들르 다다르 우러르 잇따르 뒤따르");

    // Two words with one spelling, told apart by what the learner's entry says it means.
    private static readonly (string Stem, string[] Irregular, string[] Regular)[] Homographs =
    [
        ("걷", ["walk"], ["roll", "fold", "collect", "gather", "lift"]),
        ("묻", ["ask", "inquire"], ["bury", "stain", "smear"]),
        ("굽", ["bake", "roast", "grill", "broil"], ["bend", "bent", "crooked"]),
    ];

    // Stems with forms of their own (아니에요, 퍼요, 드세요, 그래요), or without some forms (갖다, 서툴다).
    private static readonly FrozenSet<string> Unsupported = Set("이 아니 푸 비 말 이르 푸르 노르 데리 갖 서툴 머물 서둘 계시 드시 주무시 잡수시 그러 이러 저러 어쩌");

    private static readonly FrozenDictionary<string, (string Word, string Meaning)> LookAlikes =
        new Dictionary<string, (string, string)>
        {
            ["듣다"] = ("들다", "to lift"), ["들다"] = ("듣다", "to listen"),
            ["걷다"] = ("걸다", "to hang"), ["걸다"] = ("걷다", "to walk"),
            ["묻다"] = ("물다", "to bite"), ["물다"] = ("묻다", "to ask"),
            ["싣다"] = ("실다", ""), ["사다"] = ("살다", "to live"), ["살다"] = ("사다", "to buy"),
            ["자다"] = ("잘다", ""), ["쓰다"] = ("쓸다", "to sweep"), ["쓸다"] = ("쓰다", "to write"),
            ["가다"] = ("갈다", "to change, to grind"), ["갈다"] = ("가다", "to go"),
            ["부르다"] = ("불다", "to blow"), ["불다"] = ("부르다", "to call"),
            ["짓다"] = ("지다", "to lose"), ["지다"] = ("짓다", "to build"),
            ["낫다"] = ("나다", "to come out"), ["나다"] = ("날다", "to fly"), ["날다"] = ("나다", "to come out"),
            ["빌리다"] = ("버리다", "to throw away"), ["버리다"] = ("빌리다", "to borrow"),
            ["알다"] = ("앉다", "to sit"), ["앉다"] = ("안다", "to hug"), ["안다"] = ("앉다", "to sit"),
            ["놓다"] = ("놀다", "to play"), ["놀다"] = ("놓다", "to put"),
            ["보내다"] = ("보다", "to see"), ["받다"] = ("바르다", "to apply"),
        }.Where(pair => pair.Value.Item2.Length > 0).ToFrozenDictionary();

    /// <summary>
    /// The predicate in <paramref name="term"/>, or in <paramref name="lemma"/> when the term is
    /// not in dictionary form. Null when it is not surely a verb or adjective (바다 also ends in
    /// 다) or its stem class is not known.
    /// </summary>
    public static KoreanPredicate? Read(string? term, string? lemma, string? partOfSpeech, string? meaning)
    {
        var kind = KindOf(partOfSpeech, meaning);
        if (kind is null)
            return null;
        var dictionary = KoreanPredicateMatcher.IsDictionaryForm(term) ? term!.Trim()
            : KoreanPredicateMatcher.IsDictionaryForm(lemma) ? lemma!.Trim() : null;
        if (dictionary is null)
            return null;
        var split = dictionary.LastIndexOf(' ') + 1;
        var stem = dictionary[split..^1];
        return Classify(stem, meaning) is { } found
            ? new(dictionary, dictionary[..split], stem, found, kind.Value) : null;
    }

    /// <summary>A form of the word, or null when the word has no such form.</summary>
    public static string? Make(KoreanPredicate word, KoreanForm form)
    {
        var made = MakeLast(word, word.Class, form);
        return made is null ? null : word.Leading + made;
    }

    /// <summary>Every form these rules make, in the order of <see cref="KoreanForm"/>.</summary>
    public static ImmutableArray<(KoreanForm Form, string Text)> All(KoreanPredicate word) =>
        [.. Enum.GetValues<KoreanForm>().Select(form => (form, Text: Make(word, form)))
            .Where(made => made.Text is not null).Select(made => (made.form, made.Text!))];

    /// <summary>How an ending is written on its own, for "Type 듣다 with the ending 으면".</summary>
    public static string EndingOf(KoreanPredicate word, KoreanForm form) => form switch
    {
        KoreanForm.PolitePresent => "아/어요",
        KoreanForm.PolitePast => "았/었어요",
        KoreanForm.If => "(으)면",
        KoreanForm.And => "고",
        KoreanForm.So => "아/어서",
        KoreanForm.But => "지만",
        KoreanForm.AsYouKnow => "잖아요",
        KoreanForm.ModifierPresent => word.Kind == KoreanPredicateKind.Verb || word.IsExistential ? "는" : "(으)ㄴ",
        KoreanForm.ModifierPast => "(으)ㄴ",
        KoreanForm.ModifierFuture => "(으)ㄹ",
        _ => "아/어졌어요",
    };

    /// <summary>A word that looks or sounds close, with its meaning in English, when the list has one.</summary>
    public static (KoreanPredicate Word, string Meaning)? LookAlike(KoreanPredicate word) =>
        word.Leading.Length == 0 && LookAlikes.TryGetValue(word.Dictionary, out var other)
        && Read(other.Word, null, "verb", other.Meaning) is { } read ? (read, other.Meaning) : null;

    /// <summary>
    /// Misspelled forms a learner might make: the stem treated as the other class, the wrong
    /// vowel, a missing or extra 으. None is a form of the word (보아요 beside 봐요 is one too).
    /// </summary>
    public static ImmutableArray<string> Misspelled(KoreanPredicate word)
    {
        KoreanForm[] forms = [KoreanForm.PolitePresent, KoreanForm.PolitePast, KoreanForm.If, KoreanForm.So];
        var right = Accepted(word);
        var last = Decompose(word.Stem[^1]);
        var wrong = new List<string>();
        void Add(string? text)
        {
            if (text is not null && !right.Contains(word.Leading + text) && !wrong.Contains(word.Leading + text))
                wrong.Add(word.Leading + text);
        }
        var other = word.Class switch
        {
            KoreanStemClass.Regular => last.Final switch
            {
                DigeutFinal => KoreanStemClass.Digeut,
                BieupFinal => KoreanStemClass.Bieup,
                SiotFinal => KoreanStemClass.Siot,
                _ => (KoreanStemClass?)null,
            },
            KoreanStemClass.Ha or KoreanStemClass.RieulDrops => null,
            _ => KoreanStemClass.Regular,
        };
        if (other is { } swapped)
            foreach (var form in forms)
                Add(swapped == KoreanStemClass.Regular && last.Final == None
                    ? word.Stem + (form switch
                    {
                        KoreanForm.PolitePresent => "어요", KoreanForm.PolitePast => "었어요",
                        KoreanForm.So => "어서", _ => "으면",
                    })
                    : MakeLast(word, swapped, form));
        var bright = IsBright(word.Stem);
        if (last.Final != None)
        {
            Add(word.Stem + (bright ? "어요" : "아요"));
            Add(word.Stem + (bright ? "었어요" : "았어요"));
            Add(word.Stem + (last.Final == RieulFinal ? "으면" : "면"));
            Add(word.Stem + (bright ? "어서" : "아서"));
        }
        else
        {
            Add(word.Stem + "으면");
            Add(word.Stem + "요");
        }
        return [.. wrong];
    }

    /// <summary>The form a misspelling from <see cref="Misspelled"/> stands for, told by its ending.</summary>
    public static string? Meant(KoreanPredicate word, string misspelled)
    {
        if (misspelled.Length < 2)
            return null;
        var past = misspelled.EndsWith("어요", StringComparison.Ordinal) && misspelled.Length > 2
            && Decompose(misspelled[^3]).Final == SsangSiot;
        return misspelled[^1] switch
        {
            '면' => Make(word, KoreanForm.If),
            '서' => Make(word, KoreanForm.So),
            '요' => Make(word, past ? KoreanForm.PolitePast : KoreanForm.PolitePresent),
            _ => null,
        };
    }

    /// <summary>
    /// The part of a form that is the word, where the ending begins: 골라|요, 들|어요. A stem in ㅂ grows
    /// by a syllable (추워|요).
    /// </summary>
    public static string WordPart(KoreanPredicate word, string form)
    {
        var length = word.Leading.Length + word.Stem.Length + (word.Class == KoreanStemClass.Bieup && !KeepsStem(word, form) ? 1 : 0);
        return form[..Math.Min(length, form.Length)];
    }

    /// <summary>
    /// Every spelling that counts as a form of the word: what <see cref="All"/> makes, and the
    /// uncontracted spellings the standard also allows (보아요, 주어요, 하여요).
    /// </summary>
    public static IReadOnlySet<string> Accepted(KoreanPredicate word)
    {
        var forms = new HashSet<string>(All(word).Select(made => made.Text), StringComparer.Ordinal);
        var last = Decompose(word.Stem[^1]);
        if (last.Final == None && word.Class is KoreanStemClass.Regular or KoreanStemClass.Ha)
        {
            var vowel = word.Class == KoreanStemClass.Ha ? "여" : IsBright(word.Stem) ? "아" : "어";
            var past = word.Class == KoreanStemClass.Ha ? "였" : IsBright(word.Stem) ? "았" : "었";
            // 가아요 and 서어요 are not allowed: the same vowel must merge.
            if (word.Class == KoreanStemClass.Ha || last.Vowel is not (A or Eo))
            {
                forms.Add(word.Leading + word.Stem + vowel + "요");
                forms.Add(word.Leading + word.Stem + vowel + "서");
                forms.Add(word.Leading + word.Stem + past + "어요");
            }
        }
        if (word.Stem == "놓")
            forms.UnionWith(["놔요", "놨어요", "놔서"]);
        return forms;
    }

    /// <summary>
    /// What a stem is spelled as before each kind of ending, for finding the word in a text
    /// (<c>KoreanWordForms</c>). <see cref="Open"/> and <see cref="OpenPast"/> are the uncontracted
    /// spellings (되어, 주었), null when the vowels must merge; <see cref="Bieup"/> is null after a consonant.
    /// </summary>
    internal sealed record Spellings(string WithoutRieul, string Vowel, string Past, string? Open, string? OpenPast,
        string Eu, string EuWithoutRieul, string Nieun, string Rieul, string? Bieup);

    internal static Spellings SpellingsOf(KoreanPredicate word)
    {
        var (stem, kind) = (word.Stem, word.Class);
        var last = Decompose(stem[^1]);
        var open = kind == KoreanStemClass.Ha ? stem + "여"
            : kind == KoreanStemClass.Regular && last.Final == None && last.Vowel is not (A or Eo)
                ? stem + (IsBright(stem) ? "아" : "어") : null;
        var withoutRieul = kind == KoreanStemClass.RieulDrops ? WithFinal(stem, None) : stem;
        return new(withoutRieul, Vowel(stem, kind), Past(stem, kind), open, open is null ? null : WithFinal(open, SsangSiot),
            kind == KoreanStemClass.RieulDrops ? stem : WithEu(stem, kind, None, string.Empty),
            WithEu(stem, kind, None, string.Empty), WithEu(stem, kind, Nieun, string.Empty),
            WithEu(stem, kind, RieulFinal, string.Empty),
            last.Final is None or RieulFinal ? WithFinal(stem, BieupFinal) : null);
    }

    /// <summary>The final consonant of a Hangul syllable as its place in the Unicode order; 0 for none, null for another character.</summary>
    internal static int? FinalOf(char c) => c is >= First and <= Last ? (c - First) % Finals : null;

    private static string? MakeLast(KoreanPredicate word, KoreanStemClass stemClass, KoreanForm form)
    {
        var stem = word.Stem;
        switch (form)
        {
            case KoreanForm.PolitePresent: return Vowel(stem, stemClass) + "요";
            case KoreanForm.PolitePast: return Past(stem, stemClass) + "어요";
            case KoreanForm.So: return Vowel(stem, stemClass) + "서";
            case KoreanForm.And: return stem + "고";
            case KoreanForm.But: return stem + "지만";
            case KoreanForm.AsYouKnow: return stem + "잖아요";
            case KoreanForm.If:
                return Decompose(stem[^1]).Final == RieulFinal ? stem + "면" : WithEu(stem, stemClass, None, "면");
            case KoreanForm.ModifierPresent:
                if (word.IsExistential)
                    return stem + "는";
                return word.Kind switch
                {
                    KoreanPredicateKind.Verb => stemClass == KoreanStemClass.RieulDrops ? WithFinal(stem, None) + "는" : stem + "는",
                    KoreanPredicateKind.Adjective => WithEu(stem, stemClass, Nieun, string.Empty),
                    _ => null,
                };
            case KoreanForm.ModifierPast:
                return word.Kind == KoreanPredicateKind.Verb && !word.IsExistential
                    ? WithEu(stem, stemClass, Nieun, string.Empty) : null;
            case KoreanForm.ModifierFuture:
                return word.Kind == KoreanPredicateKind.Unknown ? null : WithEu(stem, stemClass, RieulFinal, string.Empty);
            default:
                return word.Kind == KoreanPredicateKind.Adjective && !word.IsExistential
                    ? Vowel(stem, stemClass) + "졌어요" : null;
        }
    }

    /// <summary>The stem with 아 or 어 (들어, 봐, 해, 몰라, 추워).</summary>
    private static string Vowel(string stem, KoreanStemClass stemClass)
    {
        var last = Decompose(stem[^1]);
        var before = stem[..^1];
        var ending = IsBright(stem) ? "아" : "어";
        switch (stemClass)
        {
            case KoreanStemClass.Ha: return before + "해";
            case KoreanStemClass.EuDrops:
                return before + Compose(last.Initial, stem.Length > 1 && IsBright(before) ? A : Eo, None);
            case KoreanStemClass.Reu:
                return WithFinal(before, RieulFinal) + (IsBright(before) ? "라" : "러");
            case KoreanStemClass.Bieup:
                return WithFinal(stem, None) + (stem is "돕" or "곱" ? "와" : "워");
            case KoreanStemClass.Digeut: return WithFinal(stem, RieulFinal) + ending;
            case KoreanStemClass.Siot: return WithFinal(stem, None) + ending;
            case KoreanStemClass.Hieut: return before + Compose(last.Initial, last.Vowel == Ya ? Yae : Ae, None);
        }
        if (last.Final != None)
            return stem + ending;
        int? merged = last.Vowel switch
        {
            A or Ae or Eo or E or Yeo => last.Vowel,
            O => Wa,
            U => Wo,
            I => Yeo,
            Oe => Wae,
            _ => null,
        };
        return merged is { } vowel ? before + Compose(last.Initial, vowel, None) : stem + "어";
    }

    private static string Past(string stem, KoreanStemClass stemClass)
    {
        var made = Vowel(stem, stemClass);
        return WithFinal(made, SsangSiot);
    }

    /// <summary>
    /// The stem before an ending with 으: 으 after a consonant, nothing after a vowel or ㄹ. A final
    /// consonant (ㄴ, ㄹ) joins the last syllable.
    /// </summary>
    private static string WithEu(string stem, KoreanStemClass stemClass, int final, string rest)
    {
        var joined = stemClass switch
        {
            KoreanStemClass.Bieup => WithFinal(stem, None) + "우",
            KoreanStemClass.Digeut => WithFinal(stem, RieulFinal) + "으",
            KoreanStemClass.Siot => WithFinal(stem, None) + "으",
            KoreanStemClass.Hieut or KoreanStemClass.RieulDrops => WithFinal(stem, None),
            _ => Decompose(stem[^1]).Final == None ? stem : stem + "으",
        };
        // 돕다 keeps 우 here: 도우면, 도운.
        return (final == None ? joined : WithFinal(joined, final)) + rest;
    }

    internal static KoreanPredicateKind? KindOf(string? partOfSpeech, string? meaning)
    {
        switch (partOfSpeech?.Trim().ToLowerInvariant())
        {
            case "verb": return KoreanPredicateKind.Verb;
            case "adjective": return KoreanPredicateKind.Adjective;
            case null or "" or "other" or "unknown" or "expression": break;
            default: return null;
        }
        var gloss = meaning?.TrimStart() ?? string.Empty;
        // "to be cold" can be either, so it gets only the forms both have.
        return gloss.StartsWith("to be ", StringComparison.OrdinalIgnoreCase) ? KoreanPredicateKind.Unknown
            : gloss.StartsWith("to ", StringComparison.OrdinalIgnoreCase) ? KoreanPredicateKind.Verb : null;
    }

    private static KoreanStemClass? Classify(string stem, string? meaning)
    {
        if (stem.Length == 0 || Unsupported.Contains(stem))
            return null;
        foreach (var homograph in Homographs)
        {
            if (stem != homograph.Stem)
                continue;
            var says = (string[] words) => words.Any(word => meaning?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
            return (says(homograph.Irregular), says(homograph.Regular)) switch
            {
                (true, false) => stem == "굽" ? KoreanStemClass.Bieup : KoreanStemClass.Digeut,
                (false, true) => KoreanStemClass.Regular,
                _ => null,
            };
        }
        var last = Decompose(stem[^1]);
        switch (last.Final)
        {
            case None:
                if (stem[^1] == '하')
                    return KoreanStemClass.Ha;
                if (stem[^1] == '르')
                    return ReuIrregular.Contains(stem) ? KoreanStemClass.Reu
                        : ReuRegular.Contains(stem) ? KoreanStemClass.EuDrops : null;
                if (last.Vowel == Eu)
                    return KoreanStemClass.EuDrops;
                return last.Vowel is A or Ae or Eo or E or Yeo or O or U or I or Oe or Wi or Ui
                    ? KoreanStemClass.Regular : null;
            case RieulFinal: return KoreanStemClass.RieulDrops;
            case BieupFinal:
                return BieupRegular.Contains(stem) ? KoreanStemClass.Regular
                    : BieupIrregular.Contains(stem) || stem.EndsWith("스럽", StringComparison.Ordinal)
                        || stem.EndsWith("롭", StringComparison.Ordinal) ? KoreanStemClass.Bieup : null;
            case DigeutFinal:
                return DigeutIrregular.Contains(stem) ? KoreanStemClass.Digeut
                    : DigeutRegular.Contains(stem) || stem[^1] == '받' ? KoreanStemClass.Regular : null;
            case SiotFinal:
                return SiotIrregular.Contains(stem) ? KoreanStemClass.Siot
                    : SiotRegular.Contains(stem) ? KoreanStemClass.Regular : null;
            case HieutFinal:
                return HieutIrregular.Contains(stem) ? KoreanStemClass.Hieut
                    : stem[^1] is '좋' or '넣' or '놓' or '낳' or '쌓' or '닿' or '찧' ? KoreanStemClass.Regular : null;
            default: return KoreanStemClass.Regular;
        }
    }

    /// <summary>아 after ㅏ, ㅑ or ㅗ; otherwise 어.</summary>
    /// <summary>
    /// Whether the stem is spelled the same in <paramref name="text"/>. An ending that only closes the
    /// last syllable leaves it as it was: 바쁘 is still there in 바쁜, and gone in 바빠요.
    /// </summary>
    internal static bool KeepsStem(KoreanPredicate read, string text)
    {
        var stem = read.Leading + read.Stem;
        if (text.Length < stem.Length || !text.StartsWith(stem[..^1], StringComparison.Ordinal))
            return false;
        var (before, after) = (Decompose(stem[^1]), Decompose(text[stem.Length - 1]));
        return (before.Initial, before.Vowel) == (after.Initial, after.Vowel) && (before.Final == 0 || before.Final == after.Final);
    }

    private static bool IsBright(string stem) => Decompose(stem[^1]).Vowel is A or Ya or O;

    private static (int Initial, int Vowel, int Final) Decompose(char c)
    {
        var index = c is >= First and <= Last ? c - First : throw new ArgumentException($"Not a Hangul syllable: {c}");
        return (index / (Vowels * Finals), index / Finals % Vowels, index % Finals);
    }

    private static char Compose(int initial, int vowel, int final) =>
        (char)(First + (initial * Vowels + vowel) * Finals + final);

    private static string WithFinal(string text, int final)
    {
        var last = Decompose(text[^1]);
        return text[..^1] + Compose(last.Initial, last.Vowel, final);
    }

    private static FrozenSet<string> Set(string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.Ordinal);
}
