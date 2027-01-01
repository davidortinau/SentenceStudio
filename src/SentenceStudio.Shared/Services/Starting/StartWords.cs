using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Starting;

/// <summary>A word to tap: what stands on the button, what it means and where it is often met (<see cref="WordSources"/>).</summary>
public sealed record StartWord(string Term, string Meaning, string Source, string Lemma, VocabularyPartOfSpeech PartOfSpeech);

/// <summary>The words of one place, under its own line ("You may have met these in dramas").</summary>
public sealed record StartWordGroup(string Source, IReadOnlyList<StartWord> Words)
{
    public string TitleKey => StartWords.GroupTextKey(Source);
}

/// <summary>A language's words to tap. <paramref name="Reviewed"/>: a person has checked it, so it may ship.</summary>
public sealed record StartWordList(string Language, string ExplainedIn, bool Reviewed, IReadOnlyList<StartWord> Words)
{
    public IReadOnlyList<StartWordGroup> Groups { get; } = StartWords.Places
        .Select(source => new StartWordGroup(source, Words.Where(word => word.Source == source).ToArray()))
        .Where(group => group.Words.Count > 0).ToArray();

    public StartWord? Find(string term) => Words.FirstOrDefault(word => word.Term == term);
}

/// <summary>
/// The fixed lists of words to tap when starting (docs/moeum.md, "Milestone 7"). A language without one skips
/// the screen, and so does a shipped build while the list is not reviewed.
/// </summary>
public static class StartWords
{
    /// <summary>The runtime setting a build turns on to show lists nobody has reviewed (Directory.Build.targets).</summary>
    public const string ShowUnreviewedSwitch = "SentenceStudio.StartWords.ShowUnreviewed";

    public static bool ShowUnreviewed => AppContext.TryGetSwitch(ShowUnreviewedSwitch, out var on) && on;

    /// <summary>The places in the order of the screen.</summary>
    public static IReadOnlyList<string> Places { get; } = [WordSources.Drama, WordSources.Class, WordSources.App, WordSources.Audio];

    public static IReadOnlyList<StartWordList> All { get; } = [new("Korean", "English", Reviewed: false,
    [
        new("친구", "friend", WordSources.Drama, "친구", VocabularyPartOfSpeech.Noun),
        new("집", "house, home", WordSources.Drama, "집", VocabularyPartOfSpeech.Noun),
        new("밥", "cooked rice, a meal", WordSources.Drama, "밥", VocabularyPartOfSpeech.Noun),
        new("보다", "to see, to watch", WordSources.Drama, "보다", VocabularyPartOfSpeech.Verb),
        new("좋아요", "it is good, I like it", WordSources.Drama, "좋다", VocabularyPartOfSpeech.Adjective),
        new("지금", "now", WordSources.Drama, "지금", VocabularyPartOfSpeech.Adverb),
        new("진짜", "really", WordSources.Drama, "진짜", VocabularyPartOfSpeech.Adverb),
        new("괜찮아요", "it is okay", WordSources.Drama, "괜찮다", VocabularyPartOfSpeech.Adjective),
        new("미안해요", "I am sorry", WordSources.Drama, "미안하다", VocabularyPartOfSpeech.Adjective),
        new("사랑해요", "I love you", WordSources.Drama, "사랑하다", VocabularyPartOfSpeech.Verb),
        new("왜", "why", WordSources.Drama, "왜", VocabularyPartOfSpeech.Adverb),
        new("같이", "together", WordSources.Drama, "같이", VocabularyPartOfSpeech.Adverb),
        new("기다리다", "to wait", WordSources.Drama, "기다리다", VocabularyPartOfSpeech.Verb),
        new("안녕하세요", "hello", WordSources.Class, "안녕하다", VocabularyPartOfSpeech.Expression),
        new("감사합니다", "thank you", WordSources.Class, "감사하다", VocabularyPartOfSpeech.Expression),
        new("네", "yes", WordSources.Class, "네", VocabularyPartOfSpeech.Expression),
        new("아니요", "no", WordSources.Class, "아니요", VocabularyPartOfSpeech.Expression),
        new("학교", "school", WordSources.Class, "학교", VocabularyPartOfSpeech.Noun),
        new("선생님", "teacher", WordSources.Class, "선생님", VocabularyPartOfSpeech.Noun),
        new("학생", "student", WordSources.Class, "학생", VocabularyPartOfSpeech.Noun),
        new("책", "book", WordSources.Class, "책", VocabularyPartOfSpeech.Noun),
        new("이름", "name", WordSources.Class, "이름", VocabularyPartOfSpeech.Noun),
        new("한국어", "the Korean language", WordSources.Class, "한국어", VocabularyPartOfSpeech.Noun),
        new("공부하다", "to study", WordSources.Class, "공부하다", VocabularyPartOfSpeech.Verb),
        new("듣다", "to hear, to listen", WordSources.Class, "듣다", VocabularyPartOfSpeech.Verb),
        new("물", "water", WordSources.App, "물", VocabularyPartOfSpeech.Noun),
        new("사람", "person", WordSources.App, "사람", VocabularyPartOfSpeech.Noun),
        new("오늘", "today", WordSources.App, "오늘", VocabularyPartOfSpeech.Noun),
        new("내일", "tomorrow", WordSources.App, "내일", VocabularyPartOfSpeech.Noun),
        new("많이", "a lot, much", WordSources.App, "많이", VocabularyPartOfSpeech.Adverb),
        new("먹다", "to eat", WordSources.App, "먹다", VocabularyPartOfSpeech.Verb),
        new("가다", "to go", WordSources.App, "가다", VocabularyPartOfSpeech.Verb),
        new("오다", "to come", WordSources.App, "오다", VocabularyPartOfSpeech.Verb),
        new("하다", "to do", WordSources.App, "하다", VocabularyPartOfSpeech.Verb),
        new("마시다", "to drink", WordSources.App, "마시다", VocabularyPartOfSpeech.Verb),
        new("커피", "coffee", WordSources.App, "커피", VocabularyPartOfSpeech.Noun),
        new("고양이", "cat", WordSources.App, "고양이", VocabularyPartOfSpeech.Noun),
        new("노래", "song", WordSources.Audio, "노래", VocabularyPartOfSpeech.Noun),
        new("꿈", "dream", WordSources.Audio, "꿈", VocabularyPartOfSpeech.Noun),
        new("별", "star", WordSources.Audio, "별", VocabularyPartOfSpeech.Noun),
        new("하늘", "sky", WordSources.Audio, "하늘", VocabularyPartOfSpeech.Noun),
    ])];

    /// <summary>The words to tap for a language, explained in the learner's own; null skips the screen.</summary>
    public static StartWordList? For(string? learning, string? explainIn) => For(learning, explainIn, ShowUnreviewed);

    public static StartWordList? For(string? learning, string? explainIn, bool showUnreviewed) =>
        All.FirstOrDefault(list => list.Language == learning && list.ExplainedIn == explainIn && (list.Reviewed || showUnreviewed));

    /// <summary>The tapped words as the small mountain beside the list; draw it as every other.</summary>
    public static Mountain Mountain(StartWordList list, IEnumerable<string> tapped) =>
        Progress.Mountain.BySource(tapped.Select(list.Find).OfType<StartWord>()
            .Select(word => new MountainWord(word.Term, word.Term, word.Meaning, word.Source, false, null, null, 0)).ToArray());

    public static string GroupTextKey(string source) => source switch
    {
        WordSources.Drama => "Start_MetInDramas",
        WordSources.Class => "Start_MetInClass",
        WordSources.App => "Start_MetInApp",
        WordSources.Audio => "Start_MetInMusic",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Not a place of the words to tap."),
    };

    public static string ResourceTextKey(string source) => source switch
    {
        WordSources.Drama => "Start_WordsFromDramas",
        WordSources.Class => "Start_WordsFromClass",
        WordSources.App => "Start_WordsFromApp",
        WordSources.Audio => "Start_WordsFromMusic",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Not a place of the words to tap."),
    };
}
