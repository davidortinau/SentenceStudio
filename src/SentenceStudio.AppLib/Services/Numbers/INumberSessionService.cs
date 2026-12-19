#nullable enable
namespace SentenceStudio.Services.Numbers;

/// <summary>
/// What the Number Drill needs of a session service: the EF-backed <see cref="NumberSessionService"/>
/// and the device build's plain SQL one. A service instance holds one drill's in-memory sessions.
/// </summary>
public interface INumberSessionService
{
    Task<NumberSession> StartSessionAsync(string userProfileId, string languageCode,
        NumberSessionRequest request, CancellationToken ct = default);

    Task<NumberAttemptResult> SubmitAnswerAsync(string userProfileId, Guid sessionId, NumberItem item,
        string userAnswer, int latencyMs, CancellationToken ct = default);

    Task<NumberOverrideResult> OverrideAttemptAsync(string userProfileId, NumberAttemptReceipt receipt,
        CancellationToken ct = default);

    Task<NumberSessionSummary> EndSessionAsync(Guid sessionId, CancellationToken ct = default);
}
