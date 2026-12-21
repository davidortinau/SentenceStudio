using System.Threading.RateLimiting;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// Limits a token on the diagnostics routes: one request at a time, and
/// <see cref="PermitsPerMinute"/> a minute, counted per token.
/// </summary>
/// <remarks>
/// Applied inside the admin pipeline, after the caller was admitted and the audit row opened, so
/// the key is a token the database has just accepted and a refusal is recorded. The host's
/// <c>UseRateLimiter</c> runs before authentication: there it could only key on a header nobody
/// had checked, and would answer a stranger 429 where the admin area answers 404.
/// </remarks>
internal sealed class AdminTokenRateLimiter : IAsyncDisposable
{
    public const int PermitsPerMinute = 30;
    public const int ConcurrentRequests = 1;

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<string, string>(tokenId => RateLimitPartition.GetConcurrencyLimiter(
            tokenId, _ => new ConcurrencyLimiterOptions { PermitLimit = ConcurrentRequests, QueueLimit = 0 })),
        PartitionedRateLimiter.Create<string, string>(tokenId => RateLimitPartition.GetSlidingWindowLimiter(
            tokenId, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = PermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                AutoReplenishment = true
            })));

    /// <summary>Whether this request is one the limit applies to: a token on a diagnostics route.</summary>
    public static bool Applies(Endpoint? endpoint, AdminActor actor) =>
        actor.Kind == AdminActorKind.AgentToken
        && endpoint?.Metadata.GetMetadata<AdminTokenAccessMetadata>() is { } access
        && access.Required.HasFlag(AdminTokenPermissions.Diagnostics);

    /// <summary>A lease to hold for the whole request; not acquired when the token is over its limit.</summary>
    public RateLimitLease Acquire(string tokenId) => _limiter.AttemptAcquire(tokenId);

    public ValueTask DisposeAsync() => _limiter.DisposeAsync();
}
