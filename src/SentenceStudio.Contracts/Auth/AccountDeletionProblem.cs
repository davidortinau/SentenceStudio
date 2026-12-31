namespace SentenceStudio.Contracts.Auth;

/// <summary>
/// The ProblemDetails <c>detail</c> texts that DELETE /api/auth/account sends when it refuses.
/// Clients match them exactly to show localized text, so a change here is a contract change.
/// </summary>
public static class AccountDeletionProblem
{
    public const string PartlyRemoved =
        "The account could not be deleted because some data could not be erased. "
        + "Part of your data has already been removed and cannot be restored. "
        + "Please try again to finish removing the rest.";

    public const string NothingRemoved =
        "The account could not be deleted because some data could not be erased. "
        + "Nothing was removed. Please try again.";

    /// <summary>
    /// The <c>error</c> text of the 404 it sends when the signed-in person has no account. After
    /// a request that got no answer, a second one that reads this means the first one deleted it.
    /// </summary>
    public const string AccountNotFound = "Account not found.";
}
