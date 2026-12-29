using System.Collections.Immutable;
using SentenceStudio.Services.Progress;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.WebUI.Shared;

/// <summary>The Study page's text and icons, as the iOS head words and draws them.</summary>
public static class StudyBoardText
{
    /// <summary>The first resource, "+N more" and the skill, joined with " · ".</summary>
    public static string ResourceLine(BlazorLocalizationService localize, IReadOnlyList<string> titles, string? skill)
    {
        var parts = new List<string>();
        if (titles.Count > 0)
        {
            parts.Add(titles[0]);
            if (titles.Count > 1)
                parts.Add(string.Format(localize.Culture, localize["Study_MoreCount"], titles.Count - 1));
        }
        if (!string.IsNullOrWhiteSpace(skill))
            parts.Add(skill);
        return string.Join(" · ", parts);
    }

    /// <summary>When a Recent combination was last used, on the learner's calendar.</summary>
    public static string LastUsed(BlazorLocalizationService localize, DateOnly studied, DateOnly today) =>
        StudyBoardRules.DaysSince(studied, today) switch
        {
            0 => localize["Study_UsedToday"],
            1 => localize["Study_UsedYesterday"],
            var days and < 7 => string.Format(localize.Culture, localize["Study_UsedDaysAgo"], days),
            _ => studied.ToString("d", localize.Culture),
        };

    public static string FilterTitle(BlazorLocalizationService localize, StudyActivityFilter filter) => localize[filter switch
    {
        StudyActivityFilter.TodaysPlan => "Study_FilterPlan",
        StudyActivityFilter.Recognize => "Study_GroupRecognize",
        StudyActivityFilter.Understand => "Study_GroupUnderstand",
        StudyActivityFilter.Build => "Study_GroupBuild",
        StudyActivityFilter.Express => "Study_GroupExpress",
        _ => "Study_FilterAll",
    }];

    /// <summary>A tile's Bootstrap icon (the iOS symbol's counterpart).</summary>
    public static string Icon(string route) => route switch
    {
        StudyBoardRules.DailyReviewRoute => "bi-arrow-repeat",
        StudyBoardRules.ConjugationRoute => "bi-diagram-2",
        StudyBoardRules.QuizRoute => "bi-card-checklist",
        "vocab-matching" => "bi-grid-3x3-gap",
        "minimal-pairs" => "bi-ear",
        "reading" => "bi-book",
        StudyBoardRules.VideoWatchingRoute => "bi-play-btn",
        "cloze" => "bi-puzzle",
        "translation" => "bi-translate",
        "how-do-you-say" => "bi-chat-left-dots",
        "word-association" => "bi-lightbulb",
        "writing" => "bi-pencil-square",
        "diary" => "bi-journal-text",
        "shadowing" => "bi-soundwave",
        "conversation" => "bi-chat-dots",
        "scene" => "bi-image",
        "numberdrill" => "bi-123",
        _ => "bi-circle",
    };

    /// <summary>A stable automation ID part for a stored id (letters, digits and dashes).</summary>
    public static string Key(string id) =>
        new([.. id.Select(character => char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-')]);

    /// <summary>Known and word totals over several resources, or null when none of them is counted.</summary>
    public static SentenceStudio.Application.Vocabulary.ResourceWordStats? Combined(
        IReadOnlyDictionary<string, SentenceStudio.Application.Vocabulary.ResourceWordStats> stats, IEnumerable<string> ids)
    {
        var found = ids.Where(stats.ContainsKey).Select(id => stats[id]).ToArray();
        return found.Length == 0 ? null : new(found.Sum(stat => stat.Words), found.Sum(stat => stat.Known));
    }
}
