using System.Security.Claims;

namespace Wallet.Api.Extensions;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Returns the identity provider subject from the validated access token.
    /// Player-owned resources must use this value instead of request data.
    /// </summary>
    public static string GetSubjectId(this ClaimsPrincipal principal) =>
        principal.FindFirst("sub")?.Value
        ?? throw new InvalidOperationException("The access token does not contain a 'sub' claim.");
}
