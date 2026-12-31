using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Platform;

public sealed class NativeProfileAuthService(
    IdentityAuthService identity,
    INativeProfileBootstrap profiles) : IAuthService
{
    public bool IsSignedIn => identity.IsSignedIn;
    public string? UserName => identity.UserName;
    public string? OfflineSessionOwner => identity.OfflineSessionOwner;
    public Task<bool> HasStoredSessionAsync() => identity.HasStoredSessionAsync();
    public Task<string?> GetAccessTokenAsync(string[] scopes) => identity.GetAccessTokenAsync(scopes);
    public Task SignOutAsync() => identity.SignOutAsync();
    public Task<bool> DeleteAccountAsync() => identity.DeleteAccountAsync();
    public Task<AuthAccountDeletionResult> DeleteAccountWithOutcomeAsync() =>
        identity.DeleteAccountWithOutcomeAsync();
    public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) =>
        identity.ChangePasswordAsync(currentPassword, newPassword);

    public async Task<AuthResult?> SignInAsync()
    {
        var result = await identity.SignInAsync();
        if (result is not null)
            await profiles.EnsureLocalProfileAsync(result.AccessToken);
        return result;
    }

    public async Task<AuthResult?> SignInAsync(string email, string password)
    {
        try
        {
            var result = await identity.SignInAsync(email, password);
            if (result is not null)
                await profiles.EnsureLocalProfileAsync(result.AccessToken);
            return result;
        }
        catch (TaskCanceledException ex)
        {
            throw new HttpRequestException("Native sign-in timed out contacting the API.", ex);
        }
    }

    public async Task<AuthResult?> RegisterAsync(string email, string password, string displayName)
    {
        var result = await identity.RegisterAsync(email, password, displayName);
        if (result is not null)
            await profiles.EnsureLocalProfileAsync(result.AccessToken);
        return result;
    }

    // The interface defaults report Unavailable; forward the outcome-bearing
    // account calls so the native Register and Forgot Password screens reach
    // the established Identity API instead of a dead end.
    public async Task<AuthRegistrationResult> RegisterWithOutcomeAsync(
        string email, string password, string displayName,
        CancellationToken cancellationToken = default)
    {
        var result = await identity.RegisterWithOutcomeAsync(
            email, password, displayName, cancellationToken);
        if (result is { Outcome: AuthRegistrationOutcome.SignedIn, Session: { } session })
            await profiles.EnsureLocalProfileAsync(session.AccessToken);
        return result;
    }

    public Task<AuthPasswordRecoveryResult> RequestPasswordRecoveryAsync(
        string email, CancellationToken cancellationToken = default) =>
        identity.RequestPasswordRecoveryAsync(email, cancellationToken);
}

/// <summary>Prepares the signed-in owner's local store right after sign-in.</summary>
public interface INativeProfileBootstrap
{
    Task EnsureLocalProfileAsync(string jwt);
}

/// <summary>
/// The device data layer's sign-in step: the owner's own database is created and migrated now,
/// before any read; the profile row arrives with the first pull, which readiness waits for.
/// </summary>
public sealed class DeviceProfileBootstrap(
    SentenceStudio.DeviceData.DeviceDatabases databases,
    ILogger<DeviceProfileBootstrap> logger) : INativeProfileBootstrap
{
    public async Task EnsureLocalProfileAsync(string jwt)
    {
        var owner = new JwtSecurityTokenHandler().ReadJwtToken(jwt).Claims
            .FirstOrDefault(claim => claim.Type == AuthClaimTypes.UserProfileId)?.Value;
        if (string.IsNullOrWhiteSpace(owner))
            throw new UnauthorizedAccessException("The authenticated token has no profile owner.");
        await databases.ForOwnerAsync(owner, CancellationToken.None);
        logger.LogInformation("Device database ready for the signed-in owner.");
    }
}
