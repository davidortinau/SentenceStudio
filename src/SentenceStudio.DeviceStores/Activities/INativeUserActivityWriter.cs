using SentenceStudio.Data.Stores;

namespace SentenceStudio.Native;

/// <summary>Writes the learner's UserActivity answer record (<c>history.add</c> on the device): the
/// shared <see cref="IUserActivityStore"/> under the name the native activities use.</summary>
public interface INativeUserActivityWriter : IUserActivityStore;
