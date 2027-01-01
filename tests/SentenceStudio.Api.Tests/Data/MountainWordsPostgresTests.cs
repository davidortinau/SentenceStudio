using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Data;

/// <summary>The mountain's words on PostgreSQL, for the web: one learner's, in the language they study.</summary>
public sealed class MountainWordsPostgresTests
{
    private static readonly DateTime Day = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Each_learner_reads_their_own_words_of_the_language_a_hidden_one_and_a_date_of_minus_infinity_apart()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mountain_words");
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(harness.ConnectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        await using var provider = services.BuildServiceProvider();
        var store = new MountainWordRepository(provider, NullLogger<MountainWordRepository>.Instance);
        var owners = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        await using (var db = harness.NewContext())
        {
            foreach (var (owner, language) in owners.Zip(new[] { "Korean", "German" }))
            {
                db.UserProfiles.Add(new UserProfile { Id = owner, Name = "L", NativeLanguage = "English", TargetLanguage = language });
                db.LearningResources.Add(new LearningResource { Id = "film-" + owner, UserProfileId = owner, Title = "Film", MediaType = "Video",
                    Language = "Korean", CreatedAt = Day, UpdatedAt = Day });
                foreach (var (id, own) in new[] { ("ko", "Korean"), ("de", "German"), ("es", "Spanish"), ("film", null), ("hidden", "Korean") })
                    db.VocabularyWords.Add(new VocabularyWord { Id = $"{id}-{owner}", UserProfileId = owner, TargetLanguageTerm = id,
                        NativeLanguageTerm = "meaning", Language = own, CreatedAt = id == "ko" ? DateTime.MinValue : Day, UpdatedAt = Day });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { ResourceId = "film-" + owner, VocabularyWordId = "film-" + owner });
                db.VocabularyProgresses.Add(new VocabularyProgress { UserId = owner, VocabularyWordId = "film-" + owner, TotalAttempts = 3,
                    MasteryScore = 0.1f, VerificationState = VerificationStatus.Confirmed, LastPracticedAt = Day });
            }
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt") VALUES ('VocabularyWord', {"hidden-" + owners[0]}, {owners[0]}, now())""");
        }

        var korean = (await store.GetMountainWordsAsync(owners[0])).OrderBy(word => word.Id).ToList();
        korean.Should().Equal(
            new MountainWord("film-" + owners[0], "film", "meaning", "drama", true, Day, Day, 3),
            new MountainWord("ko-" + owners[0], "ko", "meaning", null, false, null, null, 0));
        (await store.GetMountainWordsAsync(owners[1])).Should().Equal(new MountainWord("de-" + owners[1], "de", "meaning", null, false, Day, null, 0));
        (await store.GetMountainWordsAsync(string.Empty)).Should().BeEmpty();

        // With their past, and for today, in St. Louis: the day began at six in the morning UTC.
        var chicago = new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"), () => Day.AddHours(2));
        await using (var db = harness.NewContext())
        {
            foreach (var owner in owners)
            {
                var progress = await db.VocabularyProgresses.SingleAsync(row => row.VocabularyWordId == "film-" + owner);
                (progress.FirstSeenAt, progress.MasteredAt, progress.UserDeclaredAt) = (Day.AddDays(-30), DateTime.MinValue, Day.AddDays(-2));
                foreach (var (id, at) in new[] { ("before", Day.AddHours(-7)), ("today", Day) })
                    db.VocabularyLearningContexts.Add(new VocabularyLearningContext { Id = id + owner, VocabularyProgressId = progress.Id, Activity = "Quiz",
                        InputMode = "Text", LearnedAt = at, CreatedAt = at, UpdatedAt = at });
                foreach (var (word, at) in new[] { ("film", Day.AddHours(-5)), ("hidden", Day.AddHours(-5)) })
                    db.VocabularyStageChanges.Add(new VocabularyStageChange { Id = word + owner, UserProfileId = owner, VocabularyWordId = $"{word}-{owner}",
                        FromStage = VocabularyStage.Learning, ToStage = VocabularyStage.Known, ChangedAt = at });
            }
            await db.SaveChangesAsync();
        }
        var history = await store.GetMountainHistoryAsync(owners[0]);
        history.Words.Select(past => past.Word).Should().BeEquivalentTo(korean);
        var film = history.Words.Single(past => past.Word.Id == "film-" + owners[0]);
        (film.MetAt, film.MasteredAt, film.DeclaredAt).Should().Be((Day.AddDays(-30), null, Day.AddDays(-2)));
        film.Changes.Should().Contain(new MountainChange(VocabularyStage.Learning, VocabularyStage.Known, Day.AddHours(-5)));

        foreach (var set in new[] { new TodaysSet(["film-" + owners[0], "hidden-" + owners[0], "film-" + owners[1]], []), new TodaysSet([], ["film-" + owners[0], "film-" + owners[1]]) })
        {
            var today = await store.GetTodaysWordsAsync(owners[0], set, chicago);
            today.Words.Should().Equal(film.Word);
            today.StartUtc.Should().Be(Day.AddHours(-6));
            today.PracticedBefore.Should().Equal(new Dictionary<string, DateTime> { ["film-" + owners[0]] = Day.AddHours(-7) });
            today.PracticedToday.Should().Equal("film-" + owners[0]);
            today.BecameKnown.Should().Contain(("film-" + owners[0], Day.AddHours(-5)));
        }
    }
}
