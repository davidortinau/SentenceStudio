using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>A Learning Resource's study history (issue #219), for the same reason an interface.</summary>
public interface INativeResourceStudySummaries : SentenceStudio.Data.Stores.IResourceStudySummaryStore;
