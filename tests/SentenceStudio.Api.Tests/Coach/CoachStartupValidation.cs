using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// Runs the options startup validation a host runs in <c>StartAsync</c>, against a bare provider.
/// </summary>
/// <remarks>
/// With Microsoft.Extensions.Hosting 11 the host calls <c>ValidateAsync</c> on every registered
/// <see cref="IAsyncStartupValidator"/>, unless a custom validator is registered only under the
/// obsolete synchronous <c>IStartupValidator</c>. The API registers none: <c>ValidateOnStart</c>
/// exposes its built-in validator under both contracts as the same singleton. So this is the
/// pass a booting host makes, and a failure here is a host that would not have started.
/// </remarks>
internal static class CoachStartupValidation
{
    public static async Task RunAsync(IServiceProvider provider)
    {
        var validators = provider.GetServices<IAsyncStartupValidator>().ToList();
        if (validators.Count == 0)
        {
            // A provider without ValidateOnStart would otherwise "pass" by validating nothing.
            throw new InvalidOperationException(
                "No IAsyncStartupValidator is registered: nothing called ValidateOnStart.");
        }

        foreach (var validator in validators)
        {
            await validator.ValidateAsync(CancellationToken.None);
        }
    }
}
