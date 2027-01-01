using System.ComponentModel;

namespace SentenceStudio.Contracts.Coach.Intent;

/// <summary>A model-routed request to open an activity. The application checks and builds the launch.</summary>
public sealed class CoachActivityLaunchIntent
{
    [Description("The activity, by exactly one of these names; its Korean name in the app follows: Conversation (회화), VocabularyQuiz (어휘 퀴즈), VocabularyMatching (어휘 매칭), Cloze (빈칸 채우기), Translation (번역), NumberDrill (숫자 연습), Writing (쓰기), Reading (읽기), Shadowing (섀도잉: listen to a sentence and say it), HowDoYouSay (어떻게 말하나요), WordAssociation (단어 연상), Diary (일기), Flashcards (플래시카드: the words of today's plan), Scene (장면 묘사: describe a picture), MinimalPairs (최소 대립쌍), DailyReview (데일리 리뷰: words missed in the last plan, and words coming back), Conjugation (활용형: forms of verbs and adjectives), VideoWatching (영상 시청: watch a YouTube video from their resources).")]
    public string Activity { get; set; } = string.Empty;

    [Description("The language to practise, in English (for example 'German'), only when the learner named one other than the language they study. Empty otherwise.")]
    public string? Language { get; set; }

    [Description("For Conversation: the situation in the learner's own words, such as 'getting directions' or 'ordering coffee'. Empty otherwise.")]
    public string? Scenario { get; set; }

    [Description("A learning resource's identifier from a resource tool or the screen, when the learner named one. Empty otherwise.")]
    public string? ResourceId { get; set; }

    [Description("A skill's identifier from a skill tool or the screen, when the learner named one. Empty otherwise.")]
    public string? SkillId { get; set; }
}
