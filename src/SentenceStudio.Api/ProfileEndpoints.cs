using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api;

/// <summary>
/// DTO returned by GET/PUT profile endpoints. Camel-cased over the wire by the
/// app-wide System.Text.Json defaults — do not override naming policy here.
/// </summary>
public sealed record ProfileDto(
    string Id,
    string DisplayName,
    string Email,
    string NativeLanguage,
    string TargetLanguage,
    string DisplayLanguage,
    string TargetCefrLevel,
    int PreferredSessionMinutes,
    string? OpenAiApiKey,
    string? ElevenLabsApiKey,
    string LearningMode = "LearnerLed");

/// <summary>
/// Body for PUT /api/v1/profile/me/learning-mode: "LearnerLed" or "PracticeLed"
/// (docs/known-words-plan.md). The owner comes only from the token.
/// </summary>
public sealed record UpdateLearningModeRequest(string? LearningMode);

/// <summary>
/// Body for PUT /api/v1/profile/{profileId}. Only DisplayName and
/// PreferredSessionMinutes are required; the remaining fields preserve the
/// existing profile values when omitted.
/// </summary>
public sealed record UpdateProfileRequest(
    string DisplayName,
    string? Email,
    string? NativeLanguage,
    string? TargetLanguage,
    string? DisplayLanguage,
    string? TargetCefrLevel,
    int PreferredSessionMinutes,
    string? OpenAiApiKey,
    string? ElevenLabsApiKey);

/// <summary>
/// Body for PUT /api/v1/profile/me: the learner-editable profile fields the
/// web Profile page saves, without Email or API keys. The owner is never part
/// of the body or route; it comes only from the token. The display language, the session
/// length and the level are study settings (docs/settings-by-language.md) that Settings and Sam
/// change too: one that is absent or null is left as stored, so a client that only edits the
/// name or the languages never puts back an older value of them.
/// </summary>
public sealed record UpdateOwnProfileRequest(
    string? DisplayName,
    string? NativeLanguage,
    string? TargetLanguage,
    string? DisplayLanguage,
    int? PreferredSessionMinutes,
    string? TargetCefrLevel);

/// <summary>
/// Body for PUT /api/v1/profile/me/study-settings: the session length or the display language
/// for all languages (docs/settings-by-language.md), each written alone. At least one is
/// required; an absent one is left as stored. The owner comes only from the token.
/// </summary>
public sealed record UpdateStudySettingsRequest(int? PreferredSessionMinutes, string? DisplayLanguage);

public static class ProfileEndpoints
{
    private const int MaxDisplayNameLength = 200;
    private const int MaxLanguageLength = 50;
    private const int MinPreferredSessionMinutes = 1;
    private const int MaxPreferredSessionMinutes = 480;

    public static WebApplication MapProfileEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/profile").RequireAuthorization();

        // The literal "me" segment outranks the {profileId} parameter.
        group.MapPut("/me", UpdateOwnProfile);
        group.MapPut("/me/learning-mode", UpdateLearningMode);
        group.MapPut("/me/study-settings", UpdateStudySettings);
        group.MapGet("/{profileId}", GetProfile);
        group.MapPut("/{profileId}", UpdateProfile);

        return app;
    }

    private static async Task<IResult> GetProfile(
        string profileId,
        ClaimsPrincipal user,
        [FromServices] UserProfileRepository repository,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfileEndpoints");

        var ownership = ResolveOwnership(profileId, user);
        if (ownership is not null) return ownership;

        var profile = await repository.GetByIdAsync(profileId, cancellationToken);
        if (profile is null)
        {
            logger.LogWarning("Profile {ProfileId} not found", profileId);
            return Results.NotFound();
        }

        return Results.Ok(MapToDto(profile));
    }

    private static async Task<IResult> UpdateProfile(
        string profileId,
        [FromBody] UpdateProfileRequest request,
        ClaimsPrincipal user,
        [FromServices] UserProfileRepository repository,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfileEndpoints");

        // Ownership first, then existence. Checking existence first would leak
        // whether arbitrary profileIds exist on the server (404 vs 403 split
        // against the same probed id) — the caller can never legitimately
        // target a profile other than their own, so 403 should win immediately.
        var ownership = ResolveOwnership(profileId, user);
        if (ownership is not null)
        {
            logger.LogWarning("UpdateProfile: ownership rejected for profile {ProfileId}", profileId);
            return ownership;
        }

        var profile = await repository.GetByIdAsync(profileId, cancellationToken);
        if (profile is null)
        {
            logger.LogWarning("UpdateProfile: profile {ProfileId} not found", profileId);
            return Results.NotFound();
        }

        var validationErrors = ValidateUpdateRequest(request);
        if (validationErrors.Count > 0)
        {
            logger.LogInformation(
                "UpdateProfile: validation failed for profile {ProfileId} ({ErrorCount} errors)",
                profileId, validationErrors.Count);
            return TypedResults.ValidationProblem(validationErrors);
        }

        profile.Name = request.DisplayName.Trim();
        profile.Email = request.Email?.Trim() ?? string.Empty;
        profile.NativeLanguage = request.NativeLanguage?.Trim() ?? profile.NativeLanguage;
        profile.TargetLanguage = request.TargetLanguage?.Trim() ?? profile.TargetLanguage;
        profile.DisplayLanguage = request.DisplayLanguage?.Trim() ?? profile.DisplayLanguage;
        profile.TargetCEFRLevel = request.TargetCefrLevel?.Trim() ?? profile.TargetCEFRLevel;
        profile.PreferredSessionMinutes = request.PreferredSessionMinutes;
        profile.OpenAI_APIKey = request.OpenAiApiKey;
        // ElevenLabsApiKey: accepted in the request body for forward-compatibility,
        // but the current UserProfile model has no column for it, so the value is
        // discarded here. The DTO returned to clients always reports null until a
        // future migration adds the column. The server-config ElevenLabsKey in
        // appsettings.json remains the authoritative key for now.

        var saved = await repository.SaveAsync(profile);
        if (saved < 0)
        {
            logger.LogError(
                "UpdateProfile: SaveAsync failed for profile {ProfileId}", profileId);
            return TypedResults.Problem(
                title: "Save failed",
                detail: "Unable to save profile changes. Please try again.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        // Reload after save so the response reflects whatever EF / DB defaults
        // resolved during persistence — defends against a future computed column.
        var reloaded = await repository.GetByIdAsync(profileId, cancellationToken) ?? profile;
        logger.LogInformation("UpdateProfile: profile {ProfileId} updated", profileId);
        return Results.Ok(MapToDto(reloaded));
    }

    /// <summary>
    /// Saves the signed-in learner's own editable profile fields. The owner is
    /// the token's user_profile_id claim only; Email and the API keys are never
    /// read or written here, so a concurrent change to them cannot be lost.
    /// </summary>
    private static async Task<IResult> UpdateOwnProfile(
        [FromBody] UpdateOwnProfileRequest? request,
        ClaimsPrincipal user,
        [FromServices] UserProfileRepository repository,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfileEndpoints");
        var owner = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("UpdateOwnProfile: refused a token without an owner claim");
            return Results.Unauthorized();
        }

        if (request is null)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Body"] = ["A profile body is required."]
            });

        // The stored row decides which out-of-list values are unchanged and so kept.
        var stored = await repository.GetByIdAsync(owner, cancellationToken);
        if (stored is null)
        {
            logger.LogWarning("UpdateOwnProfile: profile {ProfileId} not found", owner);
            return Results.NotFound();
        }

        var validationErrors = ValidateOwnProfileRequest(request, stored);
        if (validationErrors.Count > 0)
        {
            logger.LogInformation(
                "UpdateOwnProfile: validation failed for profile {ProfileId} ({ErrorCount} errors)",
                owner, validationErrors.Count);
            return TypedResults.ValidationProblem(validationErrors);
        }

        var saved = await repository.SaveEditableProfileForOwnerAsync(
            owner, request.DisplayName!.Trim(), request.NativeLanguage!,
            request.TargetLanguage!, request.DisplayLanguage,
            request.PreferredSessionMinutes, request.TargetCefrLevel, cancellationToken);
        if (saved == UserProfileRepository.EditableProfileSaveMissing)
        {
            logger.LogWarning("UpdateOwnProfile: profile {ProfileId} not found", owner);
            return Results.NotFound();
        }
        if (saved < 0)
        {
            logger.LogError("UpdateOwnProfile: save failed for profile {ProfileId}", owner);
            return TypedResults.Problem(
                title: "Save failed",
                detail: "Unable to save profile changes. Please try again.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        var reloaded = await repository.GetByIdAsync(owner, cancellationToken);
        if (reloaded is null)
        {
            logger.LogWarning("UpdateOwnProfile: profile {ProfileId} vanished after save", owner);
            return Results.NotFound();
        }
        logger.LogInformation("UpdateOwnProfile: profile {ProfileId} updated", owner);
        return Results.Ok(MapToDto(reloaded));
    }

    /// <summary>
    /// Each list field must be one of the shared <see cref="LearnerProfileOptions"/> choices,
    /// unless it equals the value already stored: a profile that holds an older language, a
    /// session length such as 25 or different casing can still change its name without being
    /// forced to change those fields. Only a changed value has to be a listed choice.
    /// </summary>
    private static Dictionary<string, string[]> ValidateOwnProfileRequest(
        UpdateOwnProfileRequest request, UserProfile stored)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            errors[nameof(request.DisplayName)] = ["Display name is required."];
        else if (name.Length > MaxDisplayNameLength
                 && !string.Equals(name, stored.Name, StringComparison.Ordinal))
            errors[nameof(request.DisplayName)] =
                [$"Display name must be {MaxDisplayNameLength} characters or fewer."];

        if (!LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.Languages,
                request.NativeLanguage, stored.NativeLanguage))
            errors[nameof(request.NativeLanguage)] = ["Native language is not a supported choice."];
        if (!LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.Languages,
                request.TargetLanguage, stored.TargetLanguage))
            errors[nameof(request.TargetLanguage)] = ["Target language is not a supported choice."];
        // Null is "leave as stored"; an empty or unlisted value is still refused.
        if (request.DisplayLanguage is not null
            && !LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.DisplayLanguages,
                request.DisplayLanguage, stored.DisplayLanguage))
            errors[nameof(request.DisplayLanguage)] = [DisplayLanguageError];
        if (request.PreferredSessionMinutes is { } minutes
            && !LearnerProfileOptions.IsAcceptableSessionMinutes(minutes, stored.PreferredSessionMinutes))
            errors[nameof(request.PreferredSessionMinutes)] = [SessionMinutesError];
        if (request.TargetCefrLevel is not null
            && !LearnerProfileOptions.IsAcceptable(LearnerProfileOptions.CefrLevels,
                request.TargetCefrLevel, stored.TargetCEFRLevel))
            errors[nameof(request.TargetCefrLevel)] = ["Target CEFR level must be A1 to C2."];

        return errors;
    }

    private const string DisplayLanguageError =
        "Display language must be English, Korean or Target (same as the target language).";

    private static readonly string SessionMinutesError =
        $"Preferred session minutes must be one of {string.Join(", ", LearnerProfileOptions.SessionMinutes)}.";

    /// <summary>
    /// Saves the signed-in learner's session length or display language for all languages, each
    /// as a single-column write, so no other profile field is sent or overwritten. The native
    /// apps receive the profile by download only, so this is how their Settings change these
    /// two; the change reaches every device with the profile.
    /// </summary>
    private static async Task<IResult> UpdateStudySettings(
        [FromBody] UpdateStudySettingsRequest? request,
        ClaimsPrincipal user,
        [FromServices] UserProfileRepository repository,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfileEndpoints");
        var owner = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("UpdateStudySettings: refused a token without an owner claim");
            return Results.Unauthorized();
        }

        var errors = new Dictionary<string, string[]>();
        if (request is null || (request.PreferredSessionMinutes is null && request.DisplayLanguage is null))
            errors["Body"] = ["A session length or a display language is required."];
        if (request?.PreferredSessionMinutes is { } minutes
            && !LearnerProfileOptions.SessionMinutes.Contains(minutes))
            errors[nameof(request.PreferredSessionMinutes)] = [SessionMinutesError];
        if (request?.DisplayLanguage is { } display
            && !LearnerProfileOptions.DisplayLanguages.Contains(display, StringComparer.Ordinal))
            errors[nameof(request.DisplayLanguage)] = [DisplayLanguageError];
        if (errors.Count > 0)
            return TypedResults.ValidationProblem(errors);

        if (await repository.GetByIdAsync(owner, cancellationToken) is null)
        {
            logger.LogWarning("UpdateStudySettings: profile {ProfileId} not found", owner);
            return Results.NotFound();
        }
        // Everything is validated before the first write, so a refused value never leaves the other saved.
        if ((request!.PreferredSessionMinutes is { } length
                && !await repository.SavePreferredSessionMinutesAsync(owner, length, cancellationToken))
            || (request.DisplayLanguage is { } language
                && !await repository.SaveDisplayLanguageAsync(owner, language, cancellationToken)))
        {
            logger.LogError("UpdateStudySettings: save failed for profile {ProfileId}", owner);
            return TypedResults.Problem(
                title: "Save failed",
                detail: "Unable to save the setting. Please try again.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
        var reloaded = await repository.GetByIdAsync(owner, cancellationToken);
        return reloaded is null ? Results.NotFound() : Results.Ok(MapToDto(reloaded));
    }

    private static IResult? ResolveOwnership(string profileId, ClaimsPrincipal user)
    {
        var claimProfileId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrEmpty(claimProfileId))
            return Results.Unauthorized();

        if (!string.Equals(claimProfileId, profileId, StringComparison.Ordinal))
            return Results.Forbid();

        return null;
    }

    private static Dictionary<string, string[]> ValidateUpdateRequest(UpdateProfileRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            errors[nameof(request.DisplayName)] = new[] { "Display name is required." };
        }
        else if (request.DisplayName.Trim().Length > MaxDisplayNameLength)
        {
            errors[nameof(request.DisplayName)] = new[]
            {
                $"Display name must be {MaxDisplayNameLength} characters or fewer."
            };
        }

        if (!string.IsNullOrWhiteSpace(request.NativeLanguage)
            && request.NativeLanguage.Length > MaxLanguageLength)
        {
            errors[nameof(request.NativeLanguage)] = new[]
            {
                $"Native language must be {MaxLanguageLength} characters or fewer."
            };
        }

        if (!string.IsNullOrWhiteSpace(request.TargetLanguage)
            && request.TargetLanguage.Length > MaxLanguageLength)
        {
            errors[nameof(request.TargetLanguage)] = new[]
            {
                $"Target language must be {MaxLanguageLength} characters or fewer."
            };
        }

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var trimmed = request.Email.Trim();
            if (!IsStrictlyValidEmail(trimmed))
            {
                errors[nameof(request.Email)] = new[] { "Email is not a valid address." };
            }
        }

        if (request.PreferredSessionMinutes < MinPreferredSessionMinutes
            || request.PreferredSessionMinutes > MaxPreferredSessionMinutes)
        {
            errors[nameof(request.PreferredSessionMinutes)] = new[]
            {
                $"Preferred session minutes must be between {MinPreferredSessionMinutes} and {MaxPreferredSessionMinutes}."
            };
        }

        return errors;
    }

    private static ProfileDto MapToDto(UserProfile profile) => new(
        Id: profile.Id,
        DisplayName: profile.Name ?? string.Empty,
        Email: profile.Email ?? string.Empty,
        NativeLanguage: profile.NativeLanguage,
        TargetLanguage: profile.TargetLanguage,
        DisplayLanguage: profile.DisplayLanguage ?? string.Empty,
        TargetCefrLevel: profile.TargetCEFRLevel ?? string.Empty,
        PreferredSessionMinutes: profile.PreferredSessionMinutes,
        OpenAiApiKey: profile.OpenAI_APIKey,
        ElevenLabsApiKey: null,
        LearningMode: profile.LearningMode.ToString());

    /// <summary>
    /// Saves the signed-in learner's Learning mode, the only field written. The native apps
    /// receive the profile by download only, so this is how they change the mode; the change
    /// reaches every device with the profile. No progress row is written.
    /// </summary>
    private static async Task<IResult> UpdateLearningMode(
        [FromBody] UpdateLearningModeRequest? request,
        ClaimsPrincipal user,
        [FromServices] UserProfileRepository repository,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfileEndpoints");
        var owner = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("UpdateLearningMode: refused a token without an owner claim");
            return Results.Unauthorized();
        }
        // Names only: a number would also parse, and is not part of the contract.
        if (request?.LearningMode is not ("LearnerLed" or "PracticeLed")
            || !Enum.TryParse<LearningMode>(request.LearningMode, out var mode))
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["LearningMode"] = ["LearningMode must be LearnerLed or PracticeLed."]
            });

        if (!await repository.SaveLearningModeAsync(owner, mode, cancellationToken))
        {
            logger.LogWarning("UpdateLearningMode: the mode was not saved for profile {ProfileId}", owner);
            return Results.NotFound();
        }
        var reloaded = await repository.GetByIdAsync(owner, cancellationToken);
        return reloaded is null ? Results.NotFound() : Results.Ok(MapToDto(reloaded));
    }

    // Stricter email check than EmailAddressAttribute (which accepts e.g. "missing@tld"
    // and other inputs without a dotted domain). Requires a non-empty local part with
    // no whitespace, and a domain with at least one dot.
    private static bool IsStrictlyValidEmail(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!new EmailAddressAttribute().IsValid(value)) return false;

        var atIndex = value.IndexOf('@');
        if (atIndex <= 0 || atIndex == value.Length - 1) return false;

        var local = value[..atIndex];
        var domain = value[(atIndex + 1)..];

        if (local.Length == 0 || domain.Length == 0) return false;
        if (local.Any(char.IsWhiteSpace) || domain.Any(char.IsWhiteSpace)) return false;
        if (!domain.Contains('.')) return false;

        var labels = domain.Split('.');
        if (labels.Any(string.IsNullOrEmpty)) return false;

        return true;
    }
}
