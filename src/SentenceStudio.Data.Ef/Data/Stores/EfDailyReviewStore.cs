using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary><see cref="IDailyReviewStore"/> on EF, one context per call (the page outlives a scope).</summary>
public sealed class EfDailyReviewStore(IServiceScopeFactory scopes, ILogger<EfDailyReviewStore> logger) : IDailyReviewStore
{
    private static readonly string[] FormSteps =
        [nameof(DailyReviewStepKind.MeaningForm), nameof(DailyReviewStepKind.SpotForms), nameof(DailyReviewStepKind.TypeForm)];

    public async Task<DailyReviewDay?> ReadDayAsync(string owner, IPlanDateContext date, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("Daily Review was read without a learner: nothing was read.");
            return null;
        }
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.AsNoTracking().Where(row => row.Id == owner)
            .Select(row => new { row.TargetLanguage, row.NativeLanguage }).FirstOrDefaultAsync(cancellationToken);
        if (PlanLanguageRules.Normalize(profile?.TargetLanguage) is not { } language)
            return null;

        var today = date.UserLocalDate;
        var dayKey = PlanDayRules.ToDateKey(today);
        var steps = db.DailyPlanCompletions.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Language == language && !row.PlanItemId.StartsWith(PlanDayRules.AdHocPlanItemPrefix));
        var source = await steps.Where(row => row.IsCompleted && row.Date < dayKey).OrderByDescending(row => row.Date)
            .Select(row => (DateTime?)row.Date).FirstOrDefaultAsync(cancellationToken);
        var sourceDay = source is { } found ? DateOnly.FromDateTime(found) : (DateOnly?)null;
        var todaysSteps = await steps.Where(row => row.Date == dayKey && !row.IsArchived && row.Priority < PlanStepTypes.FirstExtraPriority)
            .Select(row => new { row.ActivityType, row.IsCompleted }).ToListAsync(cancellationToken);
        var shown = todaysSteps.Where(row => PlanStepTypes.IsKnown(row.ActivityType)).ToList();

        var words = db.VocabularyWords.AsNoTracking().OwnedBy(owner).InLanguage(language);
        async Task<List<(string WordId, DateTime At)>> MissesAsync(DateOnly day)
        {
            var from = date.ToUtcMidnight(day);
            var until = date.ToUtcMidnight(day.AddDays(1));
            var rows = await db.VocabularyLearningContexts.AsNoTracking()
                .Where(answer => !answer.WasCorrect && answer.LearnedAt >= from && answer.LearnedAt < until
                    && answer.VocabularyProgress.UserId == owner)
                .Select(answer => new { answer.VocabularyProgress.VocabularyWordId, answer.LearnedAt }).ToListAsync(cancellationToken);
            return [.. rows.Select(row => (row.VocabularyWordId, row.LearnedAt))];
        }
        var misses = sourceDay is { } day ? await MissesAsync(day) : [];
        var todays = await MissesAsync(today);
        var began = date.ToUtcMidnight(today);
        var reviews = await db.DailyReviewWords.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Language == language && (row.CompletedAt == null || row.UpdatedAt >= began))
            .ToListAsync(cancellationToken);
        var changes = await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner && change.ChangedAt >= began).OrderBy(change => change.ChangedAt).ThenBy(change => change.Id)
            .Select(change => new { change.VocabularyWordId, change.FromStage, change.ChangedAt }).ToListAsync(cancellationToken);
        var key = DailyReviewRules.DayKey(today);
        string[] sessionIds =
        [
            SyncIds.ActivitySession(owner, ActivitySessionTypes.DailyReview, DailyReviewSessionRows.LaunchKey(language, key, false)),
            SyncIds.ActivitySession(owner, ActivitySessionTypes.DailyReview, DailyReviewSessionRows.LaunchKey(language, key, true)),
        ];
        var sessions = await db.ActivitySessions.AsNoTracking().Where(row => row.UserId == owner && sessionIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.StateJson, cancellationToken);
        var session = sessions.GetValueOrDefault(sessionIds[0]);
        var quick = sessions.GetValueOrDefault(sessionIds[1]);

        string[] ids = [.. DailyReviewFacts.WordIds(reviews, misses, todays,
            DailyReviewState.Read(session, owner, key), DailyReviewState.Read(quick, owner, key))];
        var mode = await db.GetLearningModeAsync(owner, cancellationToken);
        var progress = await db.VocabularyProgresses.AsNoTracking().Where(row => row.UserId == owner && ids.Contains(row.VocabularyWordId))
            .ToListAsync(cancellationToken);
        var known = progress.Where(row => VocabularyKnownRule.StageOf(mode, row) == VocabularyStage.Known)
            .Select(row => row.VocabularyWordId).ToHashSet(StringComparer.Ordinal);
        DailyReviewWordFacts Facts(VocabularyWord word) => new(word.Id, word.TargetLanguageTerm ?? string.Empty,
            word.NativeLanguageTerm ?? string.Empty, word.PartOfSpeech is { } part ? VocabularyPartOfSpeechTokens.ToToken(part) : null,
            word.Lemma, word.LexicalUnitType, known.Contains(word.Id));
        var usable = words.Where(word => word.TargetLanguageTerm != null && word.TargetLanguageTerm != ""
            && word.NativeLanguageTerm != null && word.NativeLanguageTerm != "");
        var named = await usable.Where(word => ids.Contains(word.Id)).ToListAsync(cancellationToken);
        var pool = await usable.OrderBy(word => word.Id).Take(DailyReviewSessionRows.PoolSize).ToListAsync(cancellationToken);
        var examples = await db.ExampleSentences.AsNoTracking().OwnedBy(owner)
            .Where(row => ids.Contains(row.VocabularyWordId) && row.Status != ExampleSentenceStatus.Suggested && row.TargetSentence != "")
            .Select(row => new { row.VocabularyWordId, row.TargetSentence, row.NativeSentence, row.IsCore, row.Id }).ToListAsync(cancellationToken);
        var answers = await db.DailyReviewAnswers.AsNoTracking()
            .Where(row => row.UserProfileId == owner && ids.Contains(row.VocabularyWordId) && row.SessionDay != key && row.Kind != "quick"
                && row.Step != DailyReviewAgainRules.LaterStep)
            .Select(row => new { row.VocabularyWordId, row.SessionDay, row.Step, row.WasCorrect, row.ResponseTimeMs }).ToListAsync(cancellationToken);
        var loggedSteps = await db.DailyPlanCompletions.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Language == language && row.ActivityType == ActivitySessionTypes.DailyReview && row.IsCompleted
                && row.MinutesSpent > 0 && row.Date < dayKey && !row.PlanItemId.StartsWith(PlanDayRules.AdHocPlanItemPrefix))
            .OrderByDescending(row => row.Date).Take(10).Select(row => new { row.Date, row.MinutesSpent }).ToListAsync(cancellationToken);
        var loggedIds = loggedSteps.Select(row => SyncIds.ActivitySession(owner, ActivitySessionTypes.DailyReview,
            DailyReviewSessionRows.LaunchKey(language, DailyReviewRules.DayKey(DateOnly.FromDateTime(row.Date)), false))).ToList();
        var loggedSessions = await db.ActivitySessions.AsNoTracking().Where(row => row.UserId == owner && loggedIds.Contains(row.Id))
            .Select(row => row.StateJson).ToListAsync(cancellationToken);

        return new DailyReviewFacts
        {
            UserId = owner,
            Language = language,
            NativeLanguage = profile!.NativeLanguage ?? string.Empty,
            Day = today,
            SourceDay = sourceDay,
            Misses = misses,
            TodaysMisses = todays,
            Rows = reviews,
            StageChanges = [.. changes.Select(change => (change.VocabularyWordId, change.FromStage, change.ChangedAt))],
            Words = named.ToDictionary(word => word.Id, Facts, StringComparer.Ordinal),
            MissedForms = answers.GroupBy(row => row.VocabularyWordId, StringComparer.Ordinal)
                .Where(word => word.Where(row => row.SessionDay == word.Max(other => other.SessionDay))
                    .Any(row => row.WasCorrect == false && FormSteps.Contains(row.Step)))
                .Select(word => word.Key).ToHashSet(StringComparer.Ordinal),
            Earlier = DailyReviewFacts.EarlierOf(answers.Select(row => (row.VocabularyWordId, row.SessionDay, row.Step, row.WasCorrect, row.ResponseTimeMs))),
            Examples = examples.GroupBy(row => row.VocabularyWordId, StringComparer.Ordinal)
                .Select(word => word.OrderByDescending(row => row.IsCore).ThenBy(row => row.TargetSentence.Length)
                    .ThenBy(row => row.Id, StringComparer.Ordinal).First())
                .ToDictionary(row => row.VocabularyWordId, row => (row.TargetSentence, row.NativeSentence), StringComparer.Ordinal),
            Pool = [.. pool.Select(Facts)],
            SessionJson = session,
            QuickPassJson = quick,
            PlanFinished = shown.Count > 0 && shown.TrueForAll(row => row.IsCompleted),
            Logged = DailyReviewSessionRows.Logged(owner, loggedSessions,
                loggedSteps.Select(row => (DailyReviewRules.DayKey(DateOnly.FromDateTime(row.Date)), row.MinutesSpent))),
        }.Compose();
    }

    public async Task<IReadOnlyList<DailyReviewWordFacts>> ReadKnownVerbsAsync(string owner, string language, CancellationToken cancellationToken = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mode = await db.GetLearningModeAsync(owner, cancellationToken);
        var words = db.VocabularyWords.AsNoTracking().OwnedBy(owner).InLanguage(language)
            .Where(word => word.TargetLanguageTerm != null && word.TargetLanguageTerm.EndsWith("다"));
        var rows = await db.VocabularyProgresses.AsNoTracking().Where(row => row.UserId == owner)
            .Join(words, row => row.VocabularyWordId, word => word.Id, (row, word) => new { Progress = row, Word = word })
            .OrderBy(row => row.Word.Id).ToListAsync(cancellationToken);
        return [.. rows.Where(row => VocabularyKnownRule.StageOf(mode, row.Progress) == VocabularyStage.Known).Select(row => new DailyReviewWordFacts(
            row.Word.Id, row.Word.TargetLanguageTerm!, row.Word.NativeLanguageTerm ?? string.Empty,
            row.Word.PartOfSpeech is { } part ? VocabularyPartOfSpeechTokens.ToToken(part) : null, row.Word.Lemma, row.Word.LexicalUnitType, true))];
    }

    public async Task<DailyReviewAgain?> ReadAgainAsync(string owner, string language, DateOnly day, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("\"You again\" was read without a learner: nothing was read.");
            return null;
        }
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var key = language.Trim().ToLowerInvariant();
        var texts = db.LearningResources.AsNoTracking().Where(row => row.UserProfileId == owner && !row.IsSmartResource
            && row.Transcript != null && row.Transcript != "" && row.Language != null && row.Language.Trim().ToLower() == key);
        var links = (await db.ResourceVocabularyMappings.AsNoTracking()
                .Join(texts, link => link.ResourceId, text => text.Id, (link, text) => new { link.VocabularyWordId, text.Id, text.Title, text.SourceKind, text.MediaType, text.CreatedAt })
                .OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id).ToListAsync(cancellationToken))
            .Where(row => WordSources.Counts(row.Id, isSmart: false))
            .Select(row => new DailyReviewLink(row.VocabularyWordId, row.Id, row.Title, WordSources.OfResource(row.SourceKind, row.MediaType))).ToList();
        if (links.GroupBy(link => link.WordId, StringComparer.Ordinal).All(word => word.Count() < 2))
            return null;
        var words = await db.VocabularyWords.AsNoTracking().OwnedBy(owner).InLanguage(language)
            .Where(word => word.TargetLanguageTerm != null && word.TargetLanguageTerm != "").ToListAsync(cancellationToken);
        var mode = await db.GetLearningModeAsync(owner, cancellationToken);
        var leftOut = (await db.VocabularyProgresses.AsNoTracking().Where(row => row.UserId == owner).ToListAsync(cancellationToken))
            .Where(row => VocabularyKnownRule.StageOf(mode, row) == VocabularyStage.Known).Select(row => row.VocabularyWordId).ToHashSet(StringComparer.Ordinal);
        leftOut.UnionWith(await db.DailyReviewWords.AsNoTracking().Where(row => row.UserProfileId == owner && row.CompletedAt == null)
            .Select(row => row.VocabularyWordId).ToListAsync(cancellationToken));
        leftOut.UnionWith(await db.VocabularyLearningContexts.AsNoTracking()
            .Where(row => row.VocabularyProgress.UserId == owner && row.WasCorrect
                && (row.ContextType == "Application" || row.ContextType == "Sentence" && row.Activity == "VocabularyQuiz"))
            .Select(row => row.VocabularyProgress.VocabularyWordId).Distinct().ToListAsync(cancellationToken));
        leftOut.UnionWith((await db.DailyReviewAnswers.AsNoTracking()
                .Where(row => row.UserProfileId == owner && (row.Step == nameof(DailyReviewStepKind.Sentence) || row.Step == DailyReviewAgainRules.LaterStep))
                .Select(row => new { row.VocabularyWordId, row.SessionDay, row.Step, row.WasCorrect }).ToListAsync(cancellationToken))
            .Where(row => DailyReviewAgainRules.LeavesOut(row.Step, row.WasCorrect, row.SessionDay, day)).Select(row => row.VocabularyWordId));
        return await DailyReviewAgainRules.ChooseAsync(new() { Language = language, Day = day, Words = words, Links = links, LeftOut = leftOut },
            async ids => await texts.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Transcript!, cancellationToken));
    }

    public async Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        var state = save.State;
        if (string.IsNullOrWhiteSpace(owner) || state.UserId != owner
            || save.Answer is { } given && given.UserProfileId != owner || save.Word is { } worked && worked.UserProfileId != owner)
        {
            logger.LogWarning("A Daily Review session was not saved: it is not the signed-in learner's.");
            return false;
        }
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = DailyReviewSessionRows.Id(state);
        var stored = await db.ActivitySessions.SingleOrDefaultAsync(row => row.Id == id && row.UserId == owner, cancellationToken);
        var next = DailyReviewSessionRows.Row(state, stored?.StartedAt, nowUtc);
        if (stored is null)
            db.ActivitySessions.Add(next);
        else if (!DailyReviewSessionRows.IsFurther(stored.StateJson, state))
        {
            stored.StateJson = next.StateJson;
            stored.Status = next.Status;
            stored.UpdatedAt = next.UpdatedAt;
            stored.CompletedAt = next.CompletedAt;
        }
        if (save.Answer is { } answer && !await db.DailyReviewAnswers.AnyAsync(row => row.Id == answer.Id, cancellationToken))
            db.DailyReviewAnswers.Add(answer);
        if (save.Word is { } word)
        {
            var row = await db.DailyReviewWords.SingleOrDefaultAsync(existing => existing.Id == word.Id && existing.UserProfileId == owner, cancellationToken);
            if (row is null)
                db.DailyReviewWords.Add(word);
            else
                (row.VisitsDone, row.NextVisitOn, row.MissedStep, row.CompletedAt, row.UpdatedAt) =
                    (word.VisitsDone, word.NextVisitOn, word.MissedStep, word.CompletedAt, word.UpdatedAt);
            // A merge can leave a word two rows; they were visited as one.
            foreach (var other in await db.DailyReviewWords.Where(existing => existing.UserProfileId == owner && existing.Id != word.Id
                         && existing.VocabularyWordId == word.VocabularyWordId && existing.CompletedAt == null).ToListAsync(cancellationToken))
                (other.CompletedAt, other.UpdatedAt) = (nowUtc, nowUtc);
        }
        // The step ends when the words are done, however long that took and wherever it was opened from.
        if (state is { Finished: true, IsQuickPass: false } && DailyReviewRules.ParseDay(state.Day) is { } day)
        {
            var dayKey = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            foreach (var step in await db.DailyPlanCompletions.Where(row => row.UserProfileId == owner && row.Language == state.Language
                         && row.Date == dayKey && row.ActivityType == ActivitySessionTypes.DailyReview && !row.IsArchived && !row.IsCompleted
                         && !row.PlanItemId.StartsWith(PlanDayRules.AdHocPlanItemPrefix)).ToListAsync(cancellationToken))
                (step.IsCompleted, step.CompletedAt, step.UpdatedAt) = (true, nowUtc, nowUtc);
        }
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
