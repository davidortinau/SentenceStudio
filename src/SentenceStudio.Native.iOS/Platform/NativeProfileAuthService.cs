using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Platform;

public sealed class NativeProfileAuthService(
    IdentityAuthService identity,
    INativeProfileBootstrap profiles) : IAuthService
{
    public bool IsSignedIn => identity.IsSignedIn;
    public string? UserName => identity.UserName;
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

public sealed partial class NativeProfileBootstrap(
    IHttpClientFactory clients,
    IServiceScopeFactory scopes,
    ILogger<NativeProfileBootstrap> logger,
    SentenceStudio.Native.Adapters.NativeOwnerStores? ownerStores = null) : INativeProfileBootstrap
{
    public async Task EnsureLocalProfileAsync(string jwt)
    {
        var owner = new JwtSecurityTokenHandler().ReadJwtToken(jwt).Claims
            .FirstOrDefault(claim => claim.Type == AuthClaimTypes.UserProfileId)?.Value;
        if (string.IsNullOrWhiteSpace(owner))
            throw new UnauthorizedAccessException("The authenticated token has no profile owner.");

        // The profile row belongs in the signed-in owner's own database, never
        // in the database of whoever used this device before.
        if (ownerStores is not null)
            await ownerStores.ActivateAsync(owner, CancellationToken.None);

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (await db.UserProfiles.AnyAsync(profile => profile.Id == owner))
            return;

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/profile/{Uri.EscapeDataString(owner)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        HttpResponseMessage response;
        try
        {
            response = await clients.CreateClient("AuthClient").SendAsync(request);
        }
        catch (TaskCanceledException ex)
        {
            throw new HttpRequestException("Native profile fetch timed out contacting the API.", ex);
        }
        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new UnauthorizedAccessException("The server refused the profile for this account.");
            response.EnsureSuccessStatusCode();
            var profile = await response.Content.ReadFromJsonAsync(ProfileJsonContext.Default.NativeApiProfile)
                ?? throw new InvalidOperationException("The API returned an empty profile.");
            if (!string.Equals(owner, profile.Id, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("The API profile does not match the signed-in owner.");

            db.UserProfiles.Add(new UserProfile
            {
                Id = owner,
                Name = profile.DisplayName,
                Email = profile.Email,
                NativeLanguage = string.IsNullOrWhiteSpace(profile.NativeLanguage)
                    ? string.Empty : profile.NativeLanguage,
                TargetLanguage = string.IsNullOrWhiteSpace(profile.TargetLanguage)
                    ? string.Empty : profile.TargetLanguage,
                DisplayLanguage = profile.DisplayLanguage,
                TargetCEFRLevel = profile.TargetCefrLevel,
                PreferredSessionMinutes = profile.PreferredSessionMinutes,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            logger.LogInformation("Stored an authenticated owner-scoped profile in the isolated iOS database.");
        }
    }

    private sealed record NativeApiProfile(
        string Id,
        string DisplayName,
        string Email,
        string? NativeLanguage,
        string? TargetLanguage,
        string DisplayLanguage,
        string TargetCefrLevel,
        int PreferredSessionMinutes);

    // Source-generated: reflection-based JSON fails in the NativeAOT app.
    [System.Text.Json.Serialization.JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
    [System.Text.Json.Serialization.JsonSerializable(typeof(NativeApiProfile))]
    private sealed partial class ProfileJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
}
