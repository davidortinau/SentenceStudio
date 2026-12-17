using System.Security.Claims;
using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Diagnostics;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.WebApp.Auth;

public static class AccountEndpoints
{
    // Logger category for password reset logging
    private class PasswordResetLogger { }
    
    // Supported cultures for localization (used by SetCulture and AutoSignIn)
    private static readonly string[] SupportedCultures = { "en", "ko" };

    public static void MapAccountEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/account-action").AllowAnonymous();

        group.MapPost("/Logout", async (
            SignInManager<ApplicationUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return Results.Redirect("/");
        })
        .DisableAntiforgery();

        // GET sign-out for Blazor NavigateTo(forceLoad:true) — clears server cookie
        group.MapGet("/SignOut", async (
            SignInManager<ApplicationUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return Results.Redirect("/auth/login");
        });

        // Writes the ASP.NET Core culture cookie so subsequent requests in this browser
        // resolve under the chosen culture. Blazor Server circuits can't write cookies
        // directly (WebSocket transport), so Profile.razor navigates here with forceLoad.
        group.MapGet("/SetCulture", (
            [FromQuery] string culture,
            [FromQuery] string? returnUrl,
            HttpContext httpContext) =>
        {
            // Restrict to the cultures we support; fall back silently otherwise.
            var normalized = SupportedCultures.Contains(culture) ? culture : "en";
            var cookieValue = CookieRequestCultureProvider.MakeCookieValue(
                new RequestCulture(new CultureInfo(normalized)));
            httpContext.Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                cookieValue,
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                    HttpOnly = false
                });

            // Only allow local redirects — never follow external returnUrl values.
            var target = !string.IsNullOrEmpty(returnUrl) && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative)
                ? returnUrl
                : "/profile";
            return Results.Redirect(target);
        });

        // One-time auto-sign-in via token (used by Blazor Server interactive pages
        // that can't set cookies directly over WebSocket)
        group.MapGet("/AutoSignIn", async (
            [FromQuery] string userId,
            [FromQuery] string token,
            [FromQuery] string? returnUrl,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            HttpContext httpContext) =>
        {
            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Results.Redirect("/auth/login?error=InvalidLink");
            }

            var valid = await userManager.VerifyUserTokenAsync(
                user, TokenOptions.DefaultProvider, "AutoSignIn", token);
            if (!valid)
            {
                return Results.Redirect("/auth/login?error=InvalidLink");
            }

            // Link or create profile if missing (accounts from before registration fix, or migrated data)
            if (string.IsNullOrEmpty(user.UserProfileId))
            {
                var db = httpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
                var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("AutoSignIn");
                
                // Try to find an existing profile: by email first, then by display name, then first available
                var userEmail = user.Email ?? "";
                var userName = user.DisplayName ?? user.UserName ?? "";
                
                var existing = await db.UserProfiles
                    .FirstOrDefaultAsync(p => p.Email == userEmail && userEmail != "");
                if (existing is null && !string.IsNullOrEmpty(userName))
                {
                    existing = await db.UserProfiles
                        .FirstOrDefaultAsync(p => p.Name == userName);
                }
                // Last resort: if only one profile exists, it's almost certainly this user's
                if (existing is null)
                {
                    var allProfiles = await db.UserProfiles.Take(2).ToListAsync();
                    if (allProfiles.Count == 1)
                        existing = allProfiles[0];
                }

                if (existing is not null)
                {
                    // The profile id and the Identity id are the join keys an operator needs to
                    // follow this link through the rest of the log. The display name and the two
                    // addresses only say who the learner is.
                    logger.LogInformation(
                        "Linked existing UserProfile {ProfileId} (DisplayName={DisplayNamePresence}) to user {UserId} {Email}",
                        existing.Id,
                        AuthLogRedaction.DescribeDisplayName(existing.Name),
                        user.Id,
                        AuthLogRedaction.MaskEmail(userEmail));
                    user.UserProfileId = existing.Id;
                }
                else
                {
                    var profile = new UserProfile
                    {
                        Id = Guid.NewGuid().ToString(),
                        Name = user.DisplayName ?? user.Email ?? "User",
                        Email = user.Email ?? "",
                        NativeLanguage = "English",
                        TargetLanguage = "Korean",
                        CreatedAt = DateTime.UtcNow
                    };
                    db.UserProfiles.Add(profile);
                    await db.SaveChangesAsync();
                    user.UserProfileId = profile.Id;
                    logger.LogInformation(
                        "Created new UserProfile {ProfileId} for user {UserId} {Email} (no match found among {Count} profiles)",
                        profile.Id, user.Id, AuthLogRedaction.MaskEmail(userEmail), await db.UserProfiles.CountAsync());
                }
                await userManager.UpdateAsync(user);
            }

            // Write culture cookie from saved DisplayLanguage so the user's preferred locale
            // applies immediately on login, without requiring a Profile re-save.
            if (!string.IsNullOrEmpty(user.UserProfileId))
            {
                var db3 = httpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
                var profile = await db3.UserProfiles.FindAsync(user.UserProfileId);
                if (profile?.DisplayLanguage is not null)
                {
                    // The studied language's app-language choice (docs/settings-by-language.md).
                    var cultureCode = (await UserProfileRepository.GetLanguageSettingsAsync(
                            db3, profile.Id,
                            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("AutoSignIn")))
                        ?.InterfaceCulture
                        ?? profile.DisplayCulture;
                    if (SupportedCultures.Contains(cultureCode))
                    {
                        var cookieValue = CookieRequestCultureProvider.MakeCookieValue(
                            new RequestCulture(new CultureInfo(cultureCode)));
                        httpContext.Response.Cookies.Append(
                            CookieRequestCultureProvider.DefaultCookieName,
                            cookieValue,
                            new CookieOptions
                            {
                                Expires = DateTimeOffset.UtcNow.AddYears(1),
                                IsEssential = true,
                                SameSite = SameSiteMode.Lax,
                                HttpOnly = false
                            });
                    }
                }
            }

            await signInManager.SignInAsync(user, isPersistent: true);

            // active_profile_id and is_onboarded are now derived from the auth
            // cookie's user_profile_id claim (added by AppUserClaimsPrincipalFactory)
            // and from a per-request lookup in PostLoginRouter. The legacy
            // preferences writes here were leaky (singleton WebPreferencesService
            // shared across all webapp users) and got wiped on every container
            // revision restart. Source of truth is now the cookie.

            return Results.LocalRedirect(returnUrl ?? "/");
        });

        group.MapGet("/ConfirmEmail", async (
            [FromQuery] string userId,
            [FromQuery] string code,
            UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Results.Redirect("/auth/login?error=InvalidLink");
            }

            var result = await userManager.ConfirmEmailAsync(user, code);
            return result.Succeeded
                ? Results.Redirect("/auth/login?message=EmailConfirmed")
                : Results.Redirect("/auth/login?error=ConfirmFailed");
        });

        group.MapPost("/ForgotPassword", async (
            [FromForm] string email,
            UserManager<ApplicationUser> userManager,
            IAppEmailSender emailSender,
            HttpContext httpContext,
            IWebHostEnvironment env,
            ILogger<PasswordResetLogger> logger) =>
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user is not null)
            {
                var token = await userManager.GeneratePasswordResetTokenAsync(user);
                var encodedToken = Uri.EscapeDataString(token);
                var baseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
                var resetUrl = $"{baseUrl}/Account/ResetPassword?email={Uri.EscapeDataString(email)}&token={encodedToken}";

                await emailSender.SendPasswordResetLinkAsync(user, email, resetUrl);

                if (env.IsDevelopment())
                {
                    // Development-only convenience: this is the local stand-in for opening the
                    // mail client, so the link has to be usable verbatim and the reset URL carries
                    // the address in its query string. Gated on IsDevelopment so it can never run
                    // in the deployed environment; the recipient attribute is still masked so the
                    // address is not independently searchable.
                    // allow:auth-log — dev-only reset link, see comment above
                    logger.LogInformation(
                        "--- PASSWORD RESET LINK ---\nFor: {Email}\nReset URL: {ResetUrl}\n--- Copy and paste this URL into your browser ---",
                        AuthLogRedaction.MaskEmail(email), resetUrl);
                }
            }

            // Always redirect to avoid email enumeration
            return Results.Redirect("/auth/forgot-password?message=ResetSent");
        })
        .DisableAntiforgery();

        group.MapPost("/ResetPassword", async (
            [FromForm] string email,
            [FromForm] string token,
            [FromForm] string newPassword,
            UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                return Results.Redirect("/auth/login?error=InvalidLink");
            }

            var result = await userManager.ResetPasswordAsync(user, token, newPassword);
            return result.Succeeded
                ? Results.Redirect("/auth/login?message=PasswordReset")
                : Results.Redirect($"/Account/ResetPassword?error=ResetFailed&email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}");
        })
        .DisableAntiforgery();

        group.MapGet("/DeleteAccount", async (
            HttpContext context,
            [FromQuery] string? profileId,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ApplicationDbContext db,
            IPreferencesService preferences) =>
        {
            var user = await userManager.GetUserAsync(context.User);
            if (user is not null)
            {
                // Delete linked UserProfile
                if (!string.IsNullOrEmpty(user.UserProfileId))
                {
                    var profile = await db.UserProfiles.FindAsync(user.UserProfileId);
                    if (profile is not null)
                    {
                        db.UserProfiles.Remove(profile);
                        await db.SaveChangesAsync();
                    }
                }

                await signInManager.SignOutAsync();
                await userManager.DeleteAsync(user);
            }
            else if (!string.IsNullOrEmpty(profileId))
            {
                // No Identity user — delete profile by explicit ID
                var profile = await db.UserProfiles.FindAsync(profileId);
                if (profile is not null)
                {
                    db.UserProfiles.Remove(profile);
                    await db.SaveChangesAsync();
                }
            }

            // app_is_authenticated is still a webapp-wide flag for non-auth
            // code paths; clearing it on delete is fine. active_profile_id and
            // is_onboarded are now derived from the auth cookie's claims, so
            // SignOutAsync above is the real "remove".
            preferences.Remove("app_is_authenticated");

            return Results.Redirect("/auth");
        });
    }
}
