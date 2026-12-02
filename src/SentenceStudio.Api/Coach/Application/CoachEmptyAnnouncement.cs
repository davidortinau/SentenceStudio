using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Coach.Intent;

namespace SentenceStudio.Api.Coach.Application;

/// <summary>
/// Recognises a reply that says content is coming and holds none (issue 289): "Here are
/// three example sentences that use the word." and then nothing. The reply is a plain message,
/// or an answer whose only part is that announcement (issue 305).
/// </summary>
/// <remarks>
/// <para>
/// The standing instructions tell the model to put the content in the reply (issues 268 and 281);
/// this is the check behind them. The reply the Captain reported ended with a full stop, not a
/// colon, so both endings are read: a message that ends with a colon, and a message whose last
/// sentence announces ("here are", "the following") with nothing after the announcement.
/// </para>
/// <para>
/// It reads the model's own reply only, and decides one thing: whether the session service asks
/// the model once more. It never changes or refuses a reply itself. A wrong no shows the reply as
/// before. A wrong yes costs one model call, and the second reply is then shown and stored in
/// place of the first, so a complete answer read as an announcement can be lost.
/// </para>
/// </remarks>
public static class CoachEmptyAnnouncement
{
    /// <summary>
    /// Phrases that say content follows. Matched in the last sentence only, case-insensitively.
    /// One list for each language the app offers as a first language
    /// (<c>LearnerProfileOptions.Languages</c>): a learner who set no display language is written
    /// to in their first one (issue 460).
    /// </summary>
    private static readonly string[] EnglishAnnouncingPhrases =
    [
        "here are", "here is", "here's", "here’s", "below are", "below is", "the following", "as follows"
    ];

    private static readonly string[] KoreanAnnouncingPhrases = ["다음은", "다음과 같", "아래는", "아래와 같"];

    // A phrase is matched from where it starts, so "aquí tiene" is "aquí tienes" and "aquí
    // tienen" too, "aquí está" is "aquí están", and "folgende" is "folgenden" and "Folgendes".
    private static readonly string[] SpanishAnnouncingPhrases =
    [
        "aquí tiene", "aquí está", "aquí van", "a continuación", "los siguientes", "las siguientes"
    ];

    private static readonly string[] FrenchAnnouncingPhrases =
        ["voici", "ci-dessous", "comme suit", "suivants", "suivantes"];

    private static readonly string[] GermanAnnouncingPhrases =
        ["hier sind", "hier ist", "hier findest", "hier finden", "folgende", "wie folgt"];

    private static readonly string[] JapaneseAnnouncingPhrases =
        ["以下", "下記", "次の通り", "次のとおり", "次のよう", "こちらが"];

    private static readonly string[] ChineseAnnouncingPhrases =
        ["以下", "下面是", "如下", "下列", "这里是", "这里有", "這裡是", "這裡有"];

    /// <summary>
    /// In both of those lists, and two words in one: "the following" (以下は例文です。) and, after
    /// what it bounds, "at most" (この表現はA2以下です。, 这个词的难度是A2以下。). Only the first
    /// announces, so it is read only where <see cref="StandsFree"/> says nothing is bounded.
    /// </summary>
    private const string FollowingOrAtMost = "以下";

    /// <summary>
    /// What a Japanese sentence puts in front of a free-standing word: 例文は以下の通りです。,
    /// 例文を以下に示します。 A level or a quantity ends in none of them (A2, N5, 3文字, それ).
    /// </summary>
    private static readonly char[] JapaneseParticles = ['は', 'が', 'を', 'に', 'で'];

    /// <summary>The lists by the language of a tag: "es" is "es", "es-ES" and "es_MX".</summary>
    private static readonly (string Language, string[] Phrases)[] PhrasesByLanguage =
    [
        ("en", EnglishAnnouncingPhrases),
        ("ko", KoreanAnnouncingPhrases),
        ("es", SpanishAnnouncingPhrases),
        ("fr", FrenchAnnouncingPhrases),
        ("de", GermanAnnouncingPhrases),
        ("ja", JapaneseAnnouncingPhrases),
        ("zh", ChineseAnnouncingPhrases)
    ];

    /// <summary>
    /// The two lists a reply falls back to when it is not written in the display language. They
    /// are what was read for every other display language before it had a list of its own.
    /// </summary>
    private static readonly string[] EnglishAndKoreanAnnouncingPhrases =
        [.. EnglishAnnouncingPhrases, .. KoreanAnnouncingPhrases];

    /// <summary>Every list: what is read before the learner's languages are known.</summary>
    private static readonly string[] AnnouncingPhrases =
        [.. PhrasesByLanguage.SelectMany(list => list.Phrases).Distinct(StringComparer.Ordinal)];

    // The full-width marks end a sentence in Japanese and Chinese.
    private static readonly char[] SentenceEnds = ['.', '!', '?', '。', '！', '？', '\n'];

    private static readonly char[] ContentLeads = [':', '：', '—'];

    /// <summary>
    /// Marks that end a clause inside a sentence. What follows one is the reply going on in its
    /// own voice ("Sure, ..."), not a sentence the words before it introduce ("you say ...").
    /// </summary>
    private static readonly char[] ClauseEnds = [',', '，', '、', ';', '；', '-', '–', '—'];

    /// <summary>Closing marks a message can end with after its last word: quotes, brackets, emphasis.</summary>
    private static readonly char[] Closers = ['"', '\'', '”', '’', ')', ']', '*', '_', '`'];

    /// <summary>
    /// True when <paramref name="intent"/> is a reply that carries nothing but its message, or
    /// nothing but one direct-answer part, and that text announces content it does not hold.
    /// </summary>
    /// <param name="intent">The model's reply.</param>
    /// <param name="displayLanguageTag">
    /// The language the reply is written in, as <see cref="Announces"/> reads it.
    /// </param>
    /// <param name="targetLanguageTag">
    /// The language the learner studies, as <see cref="Announces"/> reads it.
    /// </param>
    public static bool IsOne(
        CoachTurnIntent intent, string? displayLanguageTag = null, string? targetLanguageTag = null)
    {
        ArgumentNullException.ThrowIfNull(intent);

        // Only the kinds whose message is the whole reply. A pedagogical answer counts when its
        // parts are empty: the shape repair then shows the message as the answer.
        if (intent.Kind is not (CoachIntentKind.NoChange or CoachIntentKind.GeneralAnswer
            or CoachIntentKind.OffTopic or CoachIntentKind.PedagogicalAnswer))
        {
            return false;
        }

        // Anything else the reply carries may be what the message announces: a vocabulary set to
        // save, an activity to open, something to remember, a follow-up question.
        if (intent.VocabularySet is not null
            || intent.ActivityLaunch is not null
            || intent.MemoryProposal is not null
            || !string.IsNullOrWhiteSpace(intent.ClarifyingQuestion))
        {
            return false;
        }

        var parts = PartsWithText(intent.PedagogicalAnswer);
        if (parts.Count == 0)
        {
            return Announces(intent.CoachMessage, displayLanguageTag, targetLanguageTag);
        }

        // Answer parts are what a message announces, with one exception (issue 305): an answer
        // whose only part is the direct answer, and that part is the announcement. The answer
        // path shows the parts and not the message, so nothing else reaches the learner. A
        // general answer's message is put in front of its parts as a part of its own (the shape
        // repair), so with a message it has two, and two or more are left alone.
        if (parts.Count > 1
            || parts[0].Kind != CoachAnswerBlockKind.Answer
            || (intent.Kind != CoachIntentKind.PedagogicalAnswer
                && !(intent.Kind == CoachIntentKind.GeneralAnswer && string.IsNullOrWhiteSpace(intent.CoachMessage))))
        {
            return false;
        }

        var pieces = parts[0].Spans
            .Where(span => span is not null && !string.IsNullOrWhiteSpace(span.Text))
            .ToList();

        // A part that ends in the language being studied ends with content: "Here is your coffee."
        // is the sentence the learner asked for, not an announcement of one.
        if (pieces[^1].Language == CoachLanguageRole.Target)
        {
            return false;
        }

        // Joined as the answer's plain text joins them.
        return Announces(
            string.Join(' ', pieces.Select(span => span.Text.Trim())), displayLanguageTag, targetLanguageTag);
    }

    /// <summary>
    /// True when <paramref name="intent"/> is a reply of the same kinds whose message is blank and
    /// which carries nothing else at all: the learner is shown an empty reply. Read for the second
    /// reply of a turn asked for twice, so that the ledger does not count a blank reply as
    /// content (issue 306). It announces nothing, so <see cref="IsOne"/> is false for it.
    /// </summary>
    public static bool IsBlank(CoachTurnIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);

        return intent.Kind is (CoachIntentKind.NoChange or CoachIntentKind.GeneralAnswer
                or CoachIntentKind.OffTopic or CoachIntentKind.PedagogicalAnswer)
            && string.IsNullOrWhiteSpace(intent.CoachMessage)
            && string.IsNullOrWhiteSpace(intent.ClarifyingQuestion)
            && intent.VocabularySet is null
            && intent.ActivityLaunch is null
            && intent.MemoryProposal is null
            && !(intent.PedagogicalAnswer?.Blocks ?? []).Any(block => block?.Spans is { } spans
                && spans.Any(span => span is not null && !string.IsNullOrWhiteSpace(span.Text)));
    }

    /// <summary>True when <paramref name="message"/> ends by announcing content and stops there.</summary>
    /// <param name="message">The text the learner would be shown.</param>
    /// <param name="displayLanguageTag">
    /// The learner's display language. An announcement is written in it, so for English and
    /// Korean only that language's phrases are read (issue 330): for a learner who reads English
    /// and studies Korean, "You can say it like this. 다음은 제 차례예요." ends with the sentence
    /// asked for, and 다음은 announces nothing. French, German, Spanish, Japanese and Chinese
    /// read their own phrases (issue 460) and, with them, what any other display language
    /// reads: the English and Korean lists, less the one <paramref name="targetLanguageTag"/>
    /// takes out. A closing colon announces in any language.
    /// </param>
    /// <param name="targetLanguageTag">
    /// The language the learner studies. It is read only when the display language is neither
    /// English nor Korean (issue 360): a learner who reads Spanish and studies Korean is given
    /// "Puedes decirlo así. 다음은 제 차례예요.", and that Korean sentence is the one asked for.
    /// The reply is not written in the language studied, so that language's list is left out and
    /// the other is kept, for a reply that fell back to it. When it is neither English nor
    /// Korean, both of those lists are kept. With no tag for either language, every list is
    /// read: the session service reads a reply that way before it knows the learner's languages.
    /// </param>
    public static bool Announces(
        string? message, string? displayLanguageTag = null, string? targetLanguageTag = null)
    {
        var text = (message ?? string.Empty).Trim().TrimEnd(Closers).TrimEnd();
        if (text.Length == 0)
        {
            return false;
        }

        if (text[^1] is ':' or '：')
        {
            return true;
        }

        // A question is an offer or a check, not an announcement.
        if (text[^1] is '?' or '？')
        {
            return false;
        }

        var body = text.TrimEnd(SentenceEnds).TrimEnd();
        var sentenceStart = body.LastIndexOfAny(SentenceEnds) + 1;
        var lineStart = body.LastIndexOf('\n') + 1;

        foreach (var phrase in PhrasesFor(displayLanguageTag, targetLanguageTag))
        {
            // Every place the phrase stands in the last sentence, last first: one that does not
            // count must not hide an earlier one that does.
            for (var at = body.LastIndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                at >= sentenceStart;
                at = at == 0 ? -1 : body.LastIndexOf(phrase, at - 1, StringComparison.OrdinalIgnoreCase))
            {
                if (at > sentenceStart && char.IsLetter(body[at - 1]) && !IsWrittenWithoutSpaces(phrase[0]))
                {
                    // The tail of another word ("where is", "there are"). Japanese and Chinese
                    // put no space between words, so a phrase there follows the word before it
                    // directly: 例文は以下の通りです。
                    continue;
                }

                if (phrase == FollowingOrAtMost && !StandsFree(body, sentenceStart, at))
                {
                    // A level or a quantity, not an announcement: この表現はA2以下です。
                    continue;
                }

                // In English you say "Here is your coffee." gives the sentence, it does not
                // announce one (issue 326). So does the sentence set off with emphasis and no
                // quotation marks: In English you say **Here is your coffee.** (issue 331).
                if (InsideQuotation(body, lineStart, at))
                {
                    continue;
                }

                // "Here's a tip: say it with 공." holds what it announces, after the colon.
                if (body.IndexOfAny(ContentLeads, at + phrase.Length) < 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// True when a quotation that opens at or after <paramref name="from"/> is still open at
    /// <paramref name="at"/>. Read from the start of the line and not of the sentence, so the
    /// second sentence of a quotation is inside it too; a quotation is not followed across lines,
    /// so a stray mark higher up cannot hide an announcement.
    /// </summary>
    /// <remarks>
    /// A run of emphasis marks (<c>**</c>, <c>*</c>, <c>__</c>, <c>_</c>, a backtick) that sets
    /// off part of a sentence is a quotation that closes with the same run (issue 331). One that
    /// opens where a sentence starts is not: a model puts a whole announcement in bold
    /// ("**Here are three example sentences.**"), and that one must still be asked for again.
    /// Nor is one that opens where a clause starts, after a comma, a semicolon or a dash
    /// ("Sure, **Here are three example sentences.**", "좋아요, **다음은 예문 세 개입니다.**"):
    /// a sentence that is given is led into by the words before it ("you say **Here is your
    /// coffee.**"), and a clause mark cuts that lead off. Nor is one that goes on in small
    /// Latin letters, which is the reply's own sentence.
    /// </remarks>
    private static bool InsideQuotation(string text, int from, int at)
    {
        // The mark that closes the open quotation, or none; an emphasis run closes with a run
        // of the same length.
        var closer = '\0';
        var closerLength = 1;

        // Emphasis that opened where a sentence or a clause starts and is still open. It hides
        // nothing; it is kept so that its closing run is not read as an opening one
        // ("**차다**를 ...").
        var standing = '\0';
        var standingLength = 0;

        for (var i = from; i < at; i++)
        {
            var mark = text[i];

            if (mark is '*' or '_' or '`')
            {
                var start = i;
                var length = 1;
                while (start + length < text.Length && text[start + length] == mark)
                {
                    length++;
                }

                i = start + length - 1;
                var before = start > 0 ? text[start - 1] : ' ';
                var after = start + length < text.Length ? text[start + length] : ' ';

                // A run closes after text and opens in front of it ("* " is a list bullet), but
                // not from inside a word: 2*3 and kick_ball open nothing. A Korean particle
                // joins a closing run directly (**차다**를), so only Latin letters and digits
                // make a word of it. A run inside a word may still close ("**kick**s"): closing
                // early can only let an announcement be seen. A mark between a word and
                // punctuation ("the note below*.") opens nothing either, as in Markdown.
                var closes = !char.IsWhiteSpace(before);
                var opens = !char.IsWhiteSpace(after)
                    && (mark == '`' || !IsLatinLetterOrDigit(before) || !IsLatinLetterOrDigit(after))
                    && (!IsMark(after) || char.IsWhiteSpace(before) || IsMark(before));

                if (closer != '\0')
                {
                    if (mark == closer && length == closerLength && closes)
                    {
                        closer = '\0';
                    }
                }
                else if (mark == standing && length == standingLength && closes)
                {
                    standing = '\0';
                }
                else if (opens
                    && !StartsSentenceOrClause(text, from, start)
                    && !(IsLatinLetter(after) && char.IsLower(after)))
                {
                    // A sentence that is given is led into by the words before it, with no
                    // clause mark between, and starts with a capital or in Korean. Emphasis
                    // after "Sure," or "좋아요," and emphasis that goes on in small letters
                    // ("Sure, **here are three example sentences.**") are the reply's own
                    // words, and still an announcement.
                    closer = mark;
                    closerLength = length;
                }
                else if (opens && standing == '\0')
                {
                    standing = mark;
                    standingLength = length;
                }

                continue;
            }

            var afterWord = i > from && char.IsLetterOrDigit(text[i - 1]);
            var beforeWord = i + 1 < text.Length && char.IsLetter(text[i + 1]);

            if (closer != '\0')
            {
                // A single mark between two Latin letters is an apostrophe ("Don't"), not the
                // end. A Korean particle joins the closing mark directly ('차다'를), so only
                // Latin letters make one.
                var apostrophe = mark is '\'' or '’'
                    && i > from && IsLatinLetter(text[i - 1])
                    && i + 1 < text.Length && IsLatinLetter(text[i + 1]);
                if (mark == closer && !apostrophe)
                {
                    closer = '\0';
                }

                continue;
            }

            closer = mark switch
            {
                '"' => '"',
                '“' => '”',
                '「' => '」',
                '『' => '』',
                // French and Spanish, and German: «Aquí tienes tu café», „Hier ist Ihr Kaffee.“
                '«' => '»',
                '„' => '“',
                '‘' => '’',
                // A straight single mark opens only in front of a word and not after one
                // ("don't", "learners'").
                '\'' when beforeWord && !afterWord => '\'',
                _ => '\0'
            };
        }

        return closer != '\0';
    }

    /// <summary>
    /// True when nothing of a sentence stands between <paramref name="from"/> and
    /// <paramref name="at"/>, or nothing of a clause: the line starts there, the sentence before
    /// has ended, or a clause mark stands just before ("Sure, ", "좋아요, ", "Okay - "). Closing
    /// marks after that end are stepped over ("**Sure!** *Here are ...", "**Sure**, *Here ...").
    /// </summary>
    private static bool StartsSentenceOrClause(string text, int from, int at)
    {
        var lead = text[from..at].TrimEnd();
        if (lead.Length == 0)
        {
            return true;
        }

        // The mark may stand outside the closing run ("**Sure**, ") or inside it ("**Sure,** ").
        var last = lead[^1];
        var inner = lead.TrimEnd(Closers).TrimEnd();
        return Array.IndexOf(SentenceEnds, last) >= 0
            || Array.IndexOf(ClauseEnds, last) >= 0
            || inner.Length == 0
            || Array.IndexOf(SentenceEnds, inner[^1]) >= 0
            || Array.IndexOf(ClauseEnds, inner[^1]) >= 0;
    }

    /// <summary>
    /// The announcing phrases read for one learner. English and Korean read their own list
    /// (issue 330). Any other display language reads its own list when it has one (issue 460),
    /// and with it the English and Korean lists, for a reply that fell back to one of them, less
    /// the list of the language studied when that is one of the two: a sentence in it is what
    /// the learner asked for (issue 360). With no tag at all every list is read.
    /// </summary>
    private static string[] PhrasesFor(string? displayLanguageTag, string? targetLanguageTag)
    {
        var own = OwnPhrases(displayLanguageTag);
        if (ReferenceEquals(own, EnglishAnnouncingPhrases) || ReferenceEquals(own, KoreanAnnouncingPhrases))
        {
            return own!;
        }

        if (string.IsNullOrWhiteSpace(displayLanguageTag) && string.IsNullOrWhiteSpace(targetLanguageTag))
        {
            return AnnouncingPhrases;
        }

        var fallBack = CoachLanguageProfile.IsLanguage(targetLanguageTag, "en") ? KoreanAnnouncingPhrases
            : CoachLanguageProfile.IsLanguage(targetLanguageTag, "ko") ? EnglishAnnouncingPhrases
            : EnglishAndKoreanAnnouncingPhrases;

        return own is null ? fallBack : [.. own, .. fallBack];
    }

    /// <summary>The list of the tag's own language, or none when it has no list.</summary>
    private static string[]? OwnPhrases(string? languageTag)
    {
        foreach (var (language, phrases) in PhrasesByLanguage)
        {
            if (CoachLanguageProfile.IsLanguage(languageTag, language))
            {
                return phrases;
            }
        }

        return null;
    }

    /// <summary>
    /// True when the word at <paramref name="at"/> bounds nothing in front of it: it starts the
    /// sentence, or follows a clause mark, a colon or a Japanese particle. After anything else
    /// (a level, a number, a counter, a noun) <see cref="FollowingOrAtMost"/> is "at most" and
    /// the sentence is complete. Spaces and emphasis marks in front are stepped over: Chinese and
    /// Japanese text often sets a Latin level off with a space ("A2 以下"). A use in the middle
    /// of a Chinese sentence (请看以下例句。) is not told from a quantity and is left unread: a
    /// wrong no shows the reply as written, and a wrong yes can replace a complete answer.
    /// </summary>
    private static bool StandsFree(string body, int sentenceStart, int at)
    {
        var before = at - 1;
        while (before >= sentenceStart && (char.IsWhiteSpace(body[before]) || body[before] is '*' or '_' or '`'))
        {
            before--;
        }

        return before < sentenceStart
            || Array.IndexOf(ClauseEnds, body[before]) >= 0
            || Array.IndexOf(ContentLeads, body[before]) >= 0
            || Array.IndexOf(JapaneseParticles, body[before]) >= 0;
    }

    /// <summary>Kana and Chinese characters: scripts that put no space between words.</summary>
    private static bool IsWrittenWithoutSpaces(char letter) =>
        letter is (>= '\u3040' and <= '\u30FF') or (>= '\u3400' and <= '\u9FFF');

    private static bool IsLatinLetter(char letter) => letter < '\u0250' && char.IsLetter(letter);

    private static bool IsLatinLetterOrDigit(char letter) => letter < '\u0250' && char.IsLetterOrDigit(letter);

    private static bool IsMark(char mark) => char.IsPunctuation(mark) || char.IsSymbol(mark);

    /// <summary>The answer's parts that hold text: the ones the shape repair keeps.</summary>
    private static List<CoachAnswerBlockIntent> PartsWithText(CoachPedagogicalAnswerIntent? answer) =>
        (answer?.Blocks ?? [])
            .Where(block => block?.Spans is { } spans
                && spans.Any(span => span is not null && !string.IsNullOrWhiteSpace(span.Text)))
            .ToList();
}
