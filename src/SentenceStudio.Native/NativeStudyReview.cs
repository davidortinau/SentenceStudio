using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native;

/// <summary>
/// What the Study screen knows about Daily Review: the day's words and session, and the study time
/// that decides what is past the plan's length.
/// </summary>
public sealed class NativeStudyReview(IDailyReviewStore store, IPlanDateContext date, IUserProfileWriteStore profiles)
{
    public Task<DailyReviewDay?> ReadAsync(string owner, CancellationToken cancellationToken) =>
        store.ReadDayAsync(owner, date, cancellationToken);

    public async Task<bool> DeclineQuickPassAsync(string owner, CancellationToken cancellationToken)
    {
        var runner = new DailyReviewRunner(store, NoLanguageHelp.Instance, date, owner, DailyReviewMode.QuickPass);
        return await runner.LoadAsync(cancellationToken) && await runner.DeclineQuickPassAsync(cancellationToken);
    }

    /// <summary>The learner's study time in <paramref name="language"/>, in minutes a day.</summary>
    public async Task<int> SessionMinutesAsync(string owner, string language, CancellationToken cancellationToken) =>
        await profiles.GetLanguageSettingsAsync(owner, cancellationToken) is { } settings
            ? settings.For(language).SessionMinutes : 0;

    /// <summary>A longer study time for the language being studied; other languages keep theirs.</summary>
    public Task<bool> SetSessionMinutesAsync(string owner, string language, int minutes, CancellationToken cancellationToken) =>
        !LearnerProfileOptions.SessionMinutes.Contains(minutes) ? Task.FromResult(false)
            : profiles.SetLanguageSettingAsync(owner, language, LearnerSettings.SessionMinutes,
                minutes.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);

    /// <summary>Putting the pass off asks nothing, so it never needs AI.</summary>
    private sealed class NoLanguageHelp : IDailyReviewLanguageHelp
    {
        public static readonly NoLanguageHelp Instance = new();

        public Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, SentenceStudio.Shared.Models.VocabularyWord word,
            string targetLanguage, string nativeLanguage, CancellationToken cancellationToken) => Task.FromResult(DailyReviewSentenceGrade.Unavailable);

        public Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}

/// <summary>A step past the study time, and the shortest longer time that would plan it.</summary>
public sealed record NativeStudyUpgrade(NativePlanCard Card, int Minutes, int LongerMinutes);
