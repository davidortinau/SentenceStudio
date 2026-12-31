#nullable enable
using System.Net;
using System.Net.Http;
using System.Text.Json;
using SentenceStudio.Contracts.Auth;

namespace SentenceStudio.Services;

/// <summary>
/// Reads the answer to <c>DELETE /api/auth/account</c> the same way on every client that sends it
/// (<see cref="IdentityAuthService"/> and the web app's server-side auth service).
/// </summary>
public static class AccountDeletionResponse
{
    /// <summary>
    /// The outcome of an answered request. A 404 that says the signed-in person has no account is
    /// a deletion: it is what a second try finds when the first one deleted the account and its
    /// answer was lost.
    /// </summary>
    public static async Task<AuthAccountDeletionResult> ReadAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return new(true);
        if (response.StatusCode == HttpStatusCode.NotFound
            && await ReadTextAsync(response, "error").ConfigureAwait(false) == AccountDeletionProblem.AccountNotFound)
            return new(true);
        return new(false, await ReadTextAsync(response, "detail").ConfigureAwait(false));
    }

    // The API refuses a delete with a ProblemDetails body whose detail tells the learner what
    // happened to their data; any other body yields no detail.
    private static async Task<string?> ReadTextAsync(HttpResponseMessage response, string property)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
                return null;
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(property, out var value)
                || value.ValueKind != JsonValueKind.String)
                return null;
            // Only the first line: a development exception page puts a stack trace after it.
            var text = value.GetString()!.Split('\n', 2)[0].Trim();
            return text.Length == 0 ? null : text;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
