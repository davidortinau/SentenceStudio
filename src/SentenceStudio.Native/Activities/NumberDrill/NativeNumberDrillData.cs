using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Numbers;

namespace SentenceStudio.Native;

/// <summary>
/// What the Number Drill's setup reads besides its session service: whether the learner's target
/// language is Korean, and the reference content its pickers list. The EF build keeps them in the
/// database (<see cref="EfNativeNumberDrillData"/>); the device build reads the embedded seed.
/// </summary>
public interface INativeNumberDrillData
{
    Task<bool> IsKoreanLearnerAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Makes the language's reference content available (the EF build seeds its database).</summary>
    Task SeedAsync(string languageCode, CancellationToken cancellationToken);

    /// <summary>The active contexts in sort order.</summary>
    Task<IReadOnlyList<NativeNumberChoice>> ListContextsAsync(CancellationToken cancellationToken);

    /// <summary>The active sub-modes of phase 2 or earlier, with their phase.</summary>
    Task<IReadOnlyList<(string Code, string DisplayName, int Phase)>> ListSubModesAsync(
        CancellationToken cancellationToken);
}
