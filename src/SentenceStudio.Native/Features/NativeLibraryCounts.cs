using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native;

/// <summary>What the Library list's rows count for one owner.</summary>
/// <param name="Words">The words the owner has met in the language they study: what the Vocabulary
/// page lists as it opens, and Study's header counts.</param>
/// <param name="Skills">The owner's skill profiles that are not archived.</param>
/// <param name="Pairs">The owner's minimal pairs whose two words are both theirs.</param>
public sealed record NativeLibraryCountSet(int Words, int Skills, int Pairs);

/// <summary>
/// The Library list's counts (every row shows its count), read with one
/// COUNT per section, so the rows have numbers without loading each page. Each count uses
/// the rule its page lists by; an empty owner reads nothing.
/// </summary>
public sealed class NativeLibraryCounts(IServiceScopeFactory scopes)
{
    public async Task<NativeLibraryCountSet?> CountAsync(string owner,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        using var scope = scopes.CreateScope();
        // The device build's source, or the EF build's (AddEfNativeSliceData).
        var source = scope.ServiceProvider.GetRequiredService<ILibraryCountSource>();
        return await source.CountAsync(owner, cancellationToken);
    }
}

/// <summary>Where the Library's counts are read: EF, or the device's own database.</summary>
public interface ILibraryCountSource
{
    Task<NativeLibraryCountSet> CountAsync(string owner, CancellationToken cancellationToken);
}
