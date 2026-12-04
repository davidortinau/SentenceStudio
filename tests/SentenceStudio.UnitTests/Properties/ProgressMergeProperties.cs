using CsCheck;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Properties;

/// <summary>
/// Properties of the two ways progress rows are combined (docs/quality-gates.md, step 5): native
/// sync's concurrent merge of two copies of one row, and the fold of several rows into one. Each
/// holds for any rows and attempts CsCheck generates, not only for the cases written by hand; a
/// failure is shrunk to the smallest example and printed with its seed.
/// </summary>
public class ProgressMergeProperties
{
    private static readonly DateTime T0 = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private const int Iterations = 300;
    private static readonly string[] Activities = ["VocabularyQuiz", "Clozure", "Writing"];
    private static readonly string[] Modes = ["MultipleChoice", "Text"];

    // An attempt is identified by its id: the same id is always the same attempt (its result and
    // time come from the id), and ids come from a small range, so two sides often share attempts.
    private static readonly Gen<VocabularyLearningContext> Context =
        Gen.Int[0, 30].Select(id => new VocabularyLearningContext
        {
            Id = $"c{id}", VocabularyProgressId = "p", Activity = Activities[id % 3], InputMode = Modes[id % 2],
            WasCorrect = id % 3 != 0, LearnedAt = T0.AddMinutes(id * 37 % 120), CreatedAt = T0.AddMinutes(id * 37 % 120),
        });

    private static readonly Gen<VocabularyProgress> Progress =
        Gen.Select(Gen.Int[0, 40], Gen.Int[0, 40], Gen.Int[0, 20], Gen.Float[0f, 1f], Gen.Int[0, 60 * 24 * 30])
            .Select((total, correct, exposure, mastery, minute) => new VocabularyProgress
            {
                Id = "p", UserId = "u", VocabularyWordId = "w",
                TotalAttempts = total, CorrectAttempts = Math.Min(correct, total), ExposureCount = exposure,
                MasteryScore = mastery, FirstSeenAt = T0.AddMinutes(minute / 2),
                CreatedAt = T0.AddMinutes(minute / 2), LastPracticedAt = T0.AddMinutes(minute),
            });

    private static VocabularyProgress Copy(VocabularyProgress p) => new()
    {
        Id = p.Id, UserId = p.UserId, VocabularyWordId = p.VocabularyWordId, TotalAttempts = p.TotalAttempts,
        CorrectAttempts = p.CorrectAttempts, ExposureCount = p.ExposureCount, MasteryScore = p.MasteryScore,
        FirstSeenAt = p.FirstSeenAt, CreatedAt = p.CreatedAt, LastPracticedAt = p.LastPracticedAt,
    };

    private static (int Total, int Correct, int Exposure, float Mastery, int Streak) Outcome(VocabularyProgress p) =>
        (p.TotalAttempts, p.CorrectAttempts, p.ExposureCount, p.MasteryScore, (int)p.CurrentStreak);

    private static VocabularyProgress Merge(VocabularyProgress stored, VocabularyProgress incoming,
        VocabularyLearningContext[] storedContexts, VocabularyLearningContext[] uploaded)
    {
        VocabularyProgressConcurrentMerge.TryMerge(Copy(stored), Copy(incoming), storedContexts, uploaded,
            T0.AddDays(60), out var merged);
        return merged;
    }

    [Fact]
    public void A_concurrent_merge_never_loses_the_stored_attempts_and_stays_consistent() =>
        Gen.Select(Progress, Progress, Context.Array[0, 6], Context.Array[0, 6])
            .Sample((stored, incoming, storedContexts, uploaded) =>
            {
                var merged = Merge(stored, incoming, storedContexts, uploaded);
                return merged.TotalAttempts >= stored.TotalAttempts
                    && merged.CorrectAttempts <= merged.TotalAttempts
                    && merged.MasteryScore is >= 0f and <= 1f;
            }, iter: Iterations);

    [Fact]
    public void A_concurrent_merge_does_not_depend_on_the_order_of_the_uploaded_attempts() =>
        Gen.Select(Progress, Progress, Context.Array[0, 6], Context.Array[0, 6])
            .Sample((stored, incoming, storedContexts, uploaded) =>
                Outcome(Merge(stored, incoming, storedContexts, uploaded))
                == Outcome(Merge(stored, incoming, storedContexts, uploaded.Reverse().ToArray())),
                iter: Iterations);

    // Attempts saved in the same instant (a burst of answers, a coarse clock) tie on time.
    private static readonly Gen<VocabularyLearningContext> TiedContext =
        Gen.Int[0, 30].Select(id => new VocabularyLearningContext
        {
            Id = $"c{id}", VocabularyProgressId = "p", Activity = Activities[id % 3], InputMode = Modes[id % 2],
            WasCorrect = id % 3 != 0, LearnedAt = T0.AddMinutes(id % 3), CreatedAt = T0.AddMinutes(id % 3),
        });

    [Fact]
    public void Attempts_saved_in_the_same_instant_merge_the_same_in_any_order() =>
        Gen.Select(Progress, Progress, TiedContext.Array[0, 6], TiedContext.Array[0, 6])
            .Sample((stored, incoming, storedContexts, uploaded) =>
                Outcome(Merge(stored, incoming, storedContexts, uploaded))
                == Outcome(Merge(stored, incoming, storedContexts, uploaded.Reverse().ToArray())),
                iter: Iterations);

    [Fact]
    public void A_resent_attempt_is_counted_once() =>
        Gen.Select(Progress, Progress, Context.Array[0, 6], Context.Array[0, 6])
            .Sample((stored, incoming, storedContexts, uploaded) =>
                Outcome(Merge(stored, incoming, storedContexts, uploaded))
                == Outcome(Merge(stored, incoming, storedContexts, [.. uploaded, .. uploaded])),
                iter: Iterations);

    [Fact]
    public void A_fold_keeps_every_count_and_the_widest_dates() =>
        Gen.Select(Progress.Array[1, 4], Context.Array[0, 8])
            .Sample((rows, contexts) =>
            {
                var sources = rows.Select((row, i) => { var copy = Copy(row); copy.Id = $"p{i}"; return copy; }).ToArray();
                foreach (var context in contexts)
                    context.VocabularyProgressId = sources[Math.Abs(context.Id.GetHashCode()) % sources.Length].Id;
                var keeper = new VocabularyProgress { Id = "keeper", UserId = "u", VocabularyWordId = "w",
                    FirstSeenAt = T0.AddDays(90), CreatedAt = T0.AddDays(90), LastPracticedAt = T0 };

                VocabularyProgressFold.FoldInto(keeper, sources, contexts);

                return keeper.TotalAttempts >= sources.Sum(p => p.TotalAttempts)
                    && keeper.ExposureCount >= sources.Sum(p => p.ExposureCount)
                    && keeper.CorrectAttempts <= keeper.TotalAttempts
                    && keeper.FirstSeenAt == sources.Min(p => p.FirstSeenAt)
                    && keeper.LastPracticedAt >= sources.Max(p => p.LastPracticedAt)
                    && keeper.MasteryScore is >= 0f and <= 1f;
            }, iter: Iterations);
}
