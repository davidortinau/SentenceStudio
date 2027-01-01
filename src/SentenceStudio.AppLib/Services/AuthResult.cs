#nullable enable
using System;
using System.Collections.Generic;

namespace SentenceStudio.Services;

/// <summary>
/// Abstraction over authentication results so the IAuthService interface
/// does not leak any identity-provider-specific types (e.g. MSAL).
/// </summary>
public sealed record AuthResult(
    string AccessToken,
    string? UserName,
    DateTimeOffset ExpiresOn);

public enum AuthRegistrationOutcome
{
    SignedIn, ConfirmationRequired, Rejected, TransportFailure, Unavailable
}

public sealed record AuthRegistrationResult(
    AuthRegistrationOutcome Outcome, AuthResult? Session = null,
    IReadOnlyList<string>? ErrorCodes = null);

public enum AuthPasswordRecoveryOutcome
{
    Accepted, Rejected, TransportFailure, Unavailable
}

public sealed record AuthPasswordRecoveryResult(AuthPasswordRecoveryOutcome Outcome);

/// <summary>
/// The account deletion outcome. <see cref="Detail"/> is the server's problem detail when it
/// refused the request (for example that part of the data was already removed), else null.
/// <see cref="Unconfirmed"/> is true when the request got no answer (a timeout or a dropped
/// connection): the server may have deleted the account, so nothing is known either way.
/// </summary>
public sealed record AuthAccountDeletionResult(bool Deleted, string? Detail = null, bool Unconfirmed = false);
