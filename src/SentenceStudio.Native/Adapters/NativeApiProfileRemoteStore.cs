using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Native clients download UserProfile but never upload it, so an edit saved only on the device would be lost
/// with the next download. This writes it through the owner-checked profile API first.
/// </summary>
public sealed class NativeApiProfileRemoteStore(
    IHttpClientFactory clients,
    IAuthService auth,
    ILogger<NativeApiProfileRemoteStore> logger) : INativeProfileRemoteStore
{
    /// <summary>
    /// Saves the learner's Learning mode through PUT /api/v1/profile/me/learning-mode. Refused
    /// here unless the token's owner is the expected owner.
    /// </summary>
    public async Task<NativeProfileRemoteOutcome> SaveLearningModeAsync(
        string owner, SentenceStudio.Shared.Models.LearningMode mode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return NativeProfileRemoteOutcome.Rejected;
        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (!auth.IsSignedIn
            || !string.Equals(NativeAuthPresenter.ParseOwnerClaim(token), owner, StringComparison.Ordinal))
        {
            logger.LogWarning("Learning mode write refused an absent or mismatched token owner.");
            return NativeProfileRemoteOutcome.Rejected;
        }

        var client = clients.CreateClient("AuthClient");
        try
        {
            using var write = new HttpRequestMessage(HttpMethod.Put, "/api/v1/profile/me/learning-mode")
            {
                Content = JsonContent.Create(new LearningModeWrite(mode.ToString()),
                    NativeJson.Info<LearningModeWrite>(NativeJson.Web))
            };
            write.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(write, cancellationToken);
            if (response.IsSuccessStatusCode)
                return NativeProfileRemoteOutcome.Saved;
            logger.LogWarning("Learning mode write returned {Status}.", response.StatusCode);
            return response.StatusCode is HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway
                ? NativeProfileRemoteOutcome.TransportFailure
                : NativeProfileRemoteOutcome.Rejected;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Learning mode write could not reach the API ({FailureType}).", ex.GetType().Name);
            return NativeProfileRemoteOutcome.TransportFailure;
        }
    }

    /// <summary>
    /// Saves one study setting for all languages through PUT /api/v1/profile/me/study-settings.
    /// Refused here unless the token's owner is the expected owner.
    /// </summary>
    public async Task<NativeProfileRemoteOutcome> SaveStudySettingAsync(
        string owner, int? preferredSessionMinutes, string? displayLanguage, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner) || (preferredSessionMinutes is null && displayLanguage is null))
            return NativeProfileRemoteOutcome.Rejected;
        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (!auth.IsSignedIn
            || !string.Equals(NativeAuthPresenter.ParseOwnerClaim(token), owner, StringComparison.Ordinal))
        {
            logger.LogWarning("Study setting write refused an absent or mismatched token owner.");
            return NativeProfileRemoteOutcome.Rejected;
        }

        var client = clients.CreateClient("AuthClient");
        try
        {
            using var write = new HttpRequestMessage(HttpMethod.Put, "/api/v1/profile/me/study-settings")
            {
                Content = JsonContent.Create(new StudySettingsWrite(preferredSessionMinutes, displayLanguage),
                    NativeJson.Info<StudySettingsWrite>(NativeJson.Web))
            };
            write.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(write, cancellationToken);
            if (response.IsSuccessStatusCode)
                return NativeProfileRemoteOutcome.Saved;
            logger.LogWarning("Study setting write returned {Status}.", response.StatusCode);
            return response.StatusCode is HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway
                ? NativeProfileRemoteOutcome.TransportFailure
                : NativeProfileRemoteOutcome.Rejected;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Study setting write could not reach the API ({FailureType}).", ex.GetType().Name);
            return NativeProfileRemoteOutcome.TransportFailure;
        }
    }

    /// <summary>
    /// Saves the learner's own editable fields through PUT /api/v1/profile/me. The
    /// server takes the owner from the token, so the call is refused here unless the
    /// token's owner is the expected owner. Email and API keys are not sent.
    /// </summary>
    public async Task<NativeProfileSaveResult> SaveProfileAsync(
        string owner, NativeProfileFields fields, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner) || fields is null)
            return new(NativeProfileRemoteOutcome.Rejected);
        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (!auth.IsSignedIn
            || !string.Equals(NativeAuthPresenter.ParseOwnerClaim(token), owner,
                StringComparison.Ordinal))
        {
            logger.LogWarning("Profile write refused an absent or mismatched token owner.");
            return new(NativeProfileRemoteOutcome.Rejected);
        }

        var client = clients.CreateClient("AuthClient");
        try
        {
            using var write = new HttpRequestMessage(HttpMethod.Put, "/api/v1/profile/me")
            {
                Content = JsonContent.Create(new ProfileWrite(
                    DisplayName: fields.Name,
                    NativeLanguage: fields.NativeLanguage,
                    TargetLanguage: fields.TargetLanguage),
                    NativeJson.Info<ProfileWrite>(NativeJson.Web))
            };
            write.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(write, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Profile write returned {Status}.", response.StatusCode);
                return new(response.StatusCode is HttpStatusCode.ServiceUnavailable
                    or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway
                    ? NativeProfileRemoteOutcome.TransportFailure
                    : NativeProfileRemoteOutcome.Rejected);
            }
            var saved = await response.Content.ReadFromJsonAsync(NativeJson.Info<SavedProfile>(NativeJson.Web), cancellationToken);
            // The answer's study settings are not read: they were not sent, and a learner who
            // never chose one has it empty.
            if (saved is null || !string.Equals(saved.Id, owner, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(saved.DisplayName)
                || string.IsNullOrWhiteSpace(saved.NativeLanguage)
                || string.IsNullOrWhiteSpace(saved.TargetLanguage))
            {
                logger.LogWarning("Profile write response did not echo the signed-in owner's fields.");
                return new(NativeProfileRemoteOutcome.Rejected);
            }
            return new(NativeProfileRemoteOutcome.Saved,
                new NativeProfileFields(saved.DisplayName, saved.NativeLanguage, saved.TargetLanguage),
                saved.Email);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            logger.LogWarning("Profile write returned an unreadable body ({FailureType}).",
                ex.GetType().Name);
            return new(NativeProfileRemoteOutcome.Rejected);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Profile write could not reach the API ({FailureType}).",
                ex.GetType().Name);
            return new(NativeProfileRemoteOutcome.TransportFailure);
        }
    }

    // The request bodies keep the property names and order of the anonymous types they
    // replaced, so the JSON sent is the same (Web defaults: camelCase, nulls written).
    internal sealed record LearningModeWrite(string LearningMode);

    internal sealed record ProfileWrite(string DisplayName, string NativeLanguage, string TargetLanguage);

    internal sealed record StudySettingsWrite(int? PreferredSessionMinutes, string? DisplayLanguage);

    internal sealed record SavedProfile(
        string Id, string? DisplayName, string? Email, string? NativeLanguage,
        string? TargetLanguage, string? DisplayLanguage, string? TargetCefrLevel,
        int PreferredSessionMinutes);
}
