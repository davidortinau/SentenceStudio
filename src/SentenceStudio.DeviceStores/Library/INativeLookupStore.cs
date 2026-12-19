using SentenceStudio.Data.Stores;

namespace SentenceStudio.Native;

/// <summary>
/// The learner's lookup history for the native heads: the shared
/// <see cref="IVocabularyLookupStore"/> under the name the native features use. An interface, not
/// the shared repository, so the device build references no EF code (docs/nativeaot-phase5.md).
/// </summary>
public interface INativeLookupStore : IVocabularyLookupStore;
