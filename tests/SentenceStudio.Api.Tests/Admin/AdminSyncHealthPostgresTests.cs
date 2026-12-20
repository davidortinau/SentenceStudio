using Microsoft.EntityFrameworkCore;
using SentenceStudio.Api.Admin;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Admin;

/// <summary>
/// The sync health reads on PostgreSQL, the provider they run on: the owner counts translate.
/// Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class AdminSyncHealthPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Counts_read_correctly_on_PostgreSQL()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("synchealth");
        var learner = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();

        await using (var seed = harness.NewContext())
        {
            seed.UserProfiles.Add(new UserProfile { Id = learner, Name = "One" });
            seed.UserProfiles.Add(new UserProfile { Id = other, Name = "Two" });
            var resource = new LearningResource { Id = Guid.NewGuid().ToString(), Title = "r", UserProfileId = learner, CreatedAt = Monday, UpdatedAt = Monday.AddHours(2) };
            var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = learner, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday.AddDays(1) };
            var otherWord = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = other, TargetLanguageTerm = "t2", NativeLanguageTerm = "n2", CreatedAt = Monday, UpdatedAt = Monday.AddDays(4) };
            seed.LearningResources.Add(resource);
            seed.VocabularyWords.AddRange(word, otherWord);
            await seed.SaveChangesAsync();
            seed.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = Guid.NewGuid().ToString(), ResourceId = resource.Id, VocabularyWordId = word.Id
            });
            var progress = new VocabularyProgress { Id = Guid.NewGuid().ToString(), VocabularyWordId = word.Id, UserId = learner, UpdatedAt = Monday };
            seed.VocabularyProgresses.Add(progress);
            await seed.SaveChangesAsync();
            seed.VocabularyLearningContexts.Add(new VocabularyLearningContext
            {
                Id = Guid.NewGuid().ToString(), VocabularyProgressId = progress.Id, UpdatedAt = Monday.AddDays(2)
            });
            await seed.SaveChangesAsync();
        }

        await using var db = harness.NewContext();
        var tables = await AdminSyncHealthReader.ReadTablesAsync(db, learner, CancellationToken.None);
        long Count(string t) => tables.Single(x => x.Table == t).RowCount!.Value;
        Count("LearningResource").Should().Be(1);
        Count("VocabularyWord").Should().Be(1);
        Count("ResourceVocabularyMapping").Should().Be(1);
        Count("VocabularyProgress").Should().Be(1);
        Count("VocabularyLearningContext").Should().Be(1);
        tables.Single(x => x.Table == "VocabularyWord").NewestChangeUtc.Should().Be(Monday.AddDays(1));
        tables.Single(x => x.Table == "VocabularyLearningContext").NewestChangeUtc.Should().Be(Monday.AddDays(2));
    }
}
