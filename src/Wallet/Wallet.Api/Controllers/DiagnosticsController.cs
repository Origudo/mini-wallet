using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wallet.Api.Extensions;

namespace Wallet.Api.Controllers;

/// <summary>
/// Temporary endpoints used to verify authentication and authorization wiring.
/// Remove once real Wallet functionality is implemented.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
public sealed class DiagnosticsController : ControllerBase
{
    [HttpGet("whoami")]
    [Authorize]
    public IActionResult WhoAmI() => Ok(new
    {
        subject = User.FindFirst("sub")?.Value,
        name = User.Identity?.Name,
        roles = User.FindAll("roles").Select(claim => claim.Value).ToArray()
    });

    [HttpGet("player-only")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    public IActionResult PlayerOnly() => Ok(new { message = "player access granted" });

    [HttpGet("admin-only")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    public IActionResult AdminOnly() => Ok(new { message = "admin access granted" });
}
