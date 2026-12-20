using Microsoft.EntityFrameworkCore;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary><see cref="ITranscriptHarvestStore"/> on the EF database, writing through <see cref="ExampleSentenceRepository"/>.</summary>
public sealed class EfTranscriptHarvestStore(ApplicationDbContext db, ExampleSentenceRepository examples)
    : ITranscriptHarvestStore
{
    public Task<UserProfile?> GetProfileAsync(string userId, CancellationToken ct) =>
        db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(profile => profile.Id == userId, ct);

    public Task<List<TranscriptHarvestResource>> ListTranscriptResourcesAsync(string userId, CancellationToken ct) =>
        db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == userId && !string.IsNullOrEmpty(resource.Transcript))
            .Select(resource => new TranscriptHarvestResource(resource.Id, resource.Title, resource.Language, resource.Transcript!))
            .ToListAsync(ct);

    public Task<List<VocabularyWord>> ListResourceWordsAsync(string userId, string resourceId, CancellationToken ct) =>
        (from mapping in db.ResourceVocabularyMappings.AsNoTracking()
         join word in db.VocabularyWords.AsNoTracking() on mapping.VocabularyWordId equals word.Id
         where mapping.ResourceId == resourceId
             // Only the learner's own words (the one ownership rule).
             && word.UserProfileId == userId
         select word)
        .Distinct()
        .ToListAsync(ct);

    public Task<List<ExampleSentence>> ListExamplesForWordsAsync(string userId, IReadOnlyCollection<string> wordIds,
        CancellationToken ct) =>
        db.ExampleSentences.Where(example => wordIds.Contains(example.VocabularyWordId)).ToListAsync(ct);

    public Task<ExampleSentence?> AddReadingSentenceIfNewAsync(VocabularyWord word, string? learningResourceId,
        string targetSentence, string? nativeSentence, IReadOnlyCollection<ExampleSentence> existingForWord,
        ExampleSentenceStatus status, int capPerWordPerResource, CancellationToken ct) =>
        examples.CreateFromReadingIfNewAsync(word, learningResourceId, targetSentence, nativeSentence, existingForWord,
            status, capPerWordPerResource: capPerWordPerResource, ct: ct);
}
