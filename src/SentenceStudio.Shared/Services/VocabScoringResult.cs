using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.Abstractions;
namespace SentenceStudio.Services;

/// <summary>
/// Result of scoring a single vocabulary word from an AI grading response.
/// </summary>
public class VocabScoringResult
{
    public VocabularyWord Word { get; set; } = null!;
    public VocabularyProgress UpdatedProgress { get; set; } = null!;
    public bool WasCorrect { get; set; }
    public string? UsedForm { get; set; }
    public string? UsageExplanation { get; set; }
}
