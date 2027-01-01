using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Contracts;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Auth;

/// <summary>
/// A token is good until it expires, also when its account was deleted meanwhile. Before a request that can save
/// something the account has to be there; otherwise it is refused like an expired token, and the app signs out.
/// </summary>
/// <remarks>
/// It asks for the sign-in account and not for the profile, which some saves make when it is missing. The account
/// endpoints are left alone: a deletion that stopped halfway is finished there.
/// </remarks>
public sealed class AccountExistsMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<AccountExistsMiddleware> logger)
{
    /// <summary>Off only where requests are made for people who have no account, as in tests and with the development sign-in.</summary>
    public const string Setting = "Auth:RequireExistingAccount";

    private readonly bool _isRequired = configuration.GetValue(Setting, true);

    public async Task InvokeAsync(HttpContext context)
    {
        if (_isRequired && CanSave(context.Request)
            && context.User.Identity is { IsAuthenticated: true } identity && identity.AuthenticationType != DevAuthHandler.SchemeName
            && context.User.FindFirstValue(AuthClaimTypes.UserProfileId) is { Length: > 0 } profile)
        {
            var login = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var db = context.RequestServices.GetRequiredService<ApplicationDbContext>();
            if (!await db.Users.AnyAsync(user => user.Id == login && user.UserProfileId == profile, context.RequestAborted))
            {
                logger.LogWarning("A request to {Path} was refused: its account is gone.", context.Request.Path);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
        }
        await next(context);
    }

    private static bool CanSave(HttpRequest request) =>
        !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        && !request.Path.StartsWithSegments("/api/auth");
}
