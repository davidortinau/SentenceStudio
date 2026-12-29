using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.DailyReview;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Daily Review in the simulation: words picked, visited and answered on several devices, offline
/// too. Two devices that pick a word on the same day make one row; the later visit stands; every
/// answer is kept once, one saved again by another device of the same session included.
/// </summary>
internal sealed class DailyReviewSteps(string owner, IReadOnlyList<string> words)
{
    private static readonly DateOnly First = new(2030, 3, 1);
    private readonly HashSet<string> _answers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _picks = new(StringComparer.Ordinal);

    public async Task<string> StepAsync(SimulatedDevice device, Random random)
    {
        var store = new DeviceDailyReviewStore(device.Databases, new SignedIn(owner), NullLogger<DeviceDailyReviewStore>.Instance);
        var now = DateTime.UtcNow;
        var today = First.AddDays(random.Next(3));
        // Few words, so devices meet on the same row.
        var word = words[random.Next(6)];
        var held = await device.QueryAsync("SELECT * FROM \"DailyReviewWord\" WHERE \"VocabularyWordId\" = @word AND \"CompletedAt\" IS NULL",
            r => new DailyReviewWord
            {
                Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), VocabularyWordId = r.Str("VocabularyWordId"), Language = r.Str("Language"),
                SourceDay = r.Str("SourceDay"), PickedOn = r.Str("PickedOn"), VisitsDone = r.Int("VisitsDone"), NextVisitOn = r.Str("NextVisitOn"),
                MissedStep = r.StrOrNull("MissedStep"), CreatedAt = r.Time("CreatedAt"), UpdatedAt = r.Time("UpdatedAt"),
            }, ("@word", word));
        DailyReviewWord row;
        if (held.Count > 0)
        {
            row = held[0];
            DailyReviewRules.SettleVisit(row, today, random.Next(3) == 0 ? [DailyReviewStepKind.Recall] : [], now);
        }
        else
            row = DailyReviewRules.Pick(owner, word, "Korean", today.AddDays(-1), today, now);
        _picks.Add(row.Id);
        var day = DailyReviewRules.DayKey(today);
        var answer = new DailyReviewAnswer
        {
            Id = $"da:{word}:{day}:{random.Next(3)}", UserProfileId = owner, VocabularyWordId = word, DailyReviewWordId = row.Id, SessionDay = day,
            Kind = "visit", Step = "Recall", Prompt = "p", ExpectedAnswer = "e", UserInput = device.Name, WasCorrect = random.Next(3) switch { 0 => null, 1 => true, _ => false },
            ResponseTimeMs = 5, AnsweredAt = now,
        };
        _answers.Add(answer.Id);
        var state = new DailyReviewState { UserId = owner, Day = day, Language = "Korean", Started = true, ReturningCount = random.Next(100) };
        if (!await store.SaveAsync(owner, new(state, answer, row), now))
            throw new InvalidOperationException("The Daily Review step was not saved.");
        return $"daily review {word[..8]} on {day}: visits {row.VisitsDone}, next {row.NextVisitOn}";
    }

    public async Task CheckAsync(ApplicationDbContext db)
    {
        var answers = await db.DailyReviewAnswers.AsNoTracking().Where(row => row.UserProfileId == owner).Select(row => row.Id).ToListAsync();
        Assert.Equal(_answers.Order(StringComparer.Ordinal), answers.Order(StringComparer.Ordinal));
        var rows = await db.DailyReviewWords.AsNoTracking().Where(row => row.UserProfileId == owner).Select(row => row.Id).ToListAsync();
        Assert.Equal(_picks.Order(StringComparer.Ordinal), rows.Order(StringComparer.Ordinal));
    }

    private sealed class SignedIn(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}
