#nullable enable
using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using SentenceStudio.Contracts;

namespace SentenceStudio.Services;

/// <summary>Reads the learner a sign-in token names (the API's user-profile claim).</summary>
public static class JwtOwnerClaim
{
    /// <summary>
    /// The owner of an unexpired token that names exactly one profile, else null. The token is
    /// not validated here; the server validates it on every request.
    /// </summary>
    public static string? Parse(string? jwt) => Parse(jwt, allowExpired: false);

    /// <summary>
    /// As <see cref="Parse(string?)"/>; with <paramref name="allowExpired"/> an expired token's
    /// owner too, for the offline session that keeps the owner of a token it could not renew.
    /// </summary>
    public static string? Parse(string? jwt, bool allowExpired)
    {
        if (string.IsNullOrWhiteSpace(jwt))
            return null;
        try
        {
            var token = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
            var owners = token.Claims
                .Where(claim => claim.Type == AuthClaimTypes.UserProfileId)
                .ToArray();
            return (allowExpired || token.ValidTo > DateTime.UtcNow) && owners.Length == 1
                && !string.IsNullOrWhiteSpace(owners[0].Value)
                ? owners[0].Value : null;
        }
        catch (Exception ex) when (ex is ArgumentException or SecurityTokenException)
        {
            return null;
        }
    }
}
