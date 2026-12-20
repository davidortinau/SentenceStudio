using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

// The storage the vocabulary-driven activities (Cloze, Matching, Translation, Writing, Reading,
// Word Association, Scene, Conversation, Video Watching) use beyond the shared store interfaces
// (IUserProfileStore, ILearningResourceStore, ISkillProfileStore, IVocabularyProgressStore) and
// IVocabularyProgressService. Each has two implementations, as the shared stores do: the EF one
// (the native apps' current build, web-free) and the device one in plain SQL
// (Device/Activities, docs/nativeaot-phase2-plan.md batch C). Owner scoping is the same in both:
// every call names its owner, and an absent or other owner reads nothing and writes nothing.

/// <summary>Owned-vocabulary lookups and the one write Reading's "Remember this word" makes.</summary>
public interface INativeActivityVocabulary
{
    /// <summary>The owner's word with this native term (the lowest ID), or null.</summary>
    Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string owner);

    /// <summary>The owner's word with this target term; one their resources link comes first.</summary>
    Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string owner);

    /// <summary>
    /// Creates (or reuses) the owner's word and links it to their resource, as
    /// <see cref="LearningResourceRepository.CreateAndAttachOwnedVocabularyAsync"/>.
    /// </summary>
    Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string owner,
        CancellationToken cancellationToken = default);
}

/// <summary>Records the lookups Reading and Writing show (<c>VocabularyLookupRepository.RecordAsync</c>).</summary>
public interface INativeLookupRecorder
{
    Task<VocabularyLookupRecordStatus> RecordAsync(
        string owner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>Word Association's rounds (<see cref="WordAssociationScore"/>).</summary>
public interface INativeWordAssociationScoreStore : SentenceStudio.Data.Stores.IWordAssociationScoreStore;

/// <summary>Forwards to the registered <see cref="INativeLookupStore"/>: the EF one, or the device one.</summary>
internal sealed class RepositoryLookupRecorder(INativeLookupStore repository) : INativeLookupRecorder
{
    public Task<VocabularyLookupRecordStatus> RecordAsync(
        string owner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default) =>
        repository.RecordAsync(owner, entry, cancellationToken);
}
