using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallet.Api.Extensions;
using Wallet.Application.Common;
using Wallet.Application.Wallets;

namespace Wallet.Tests.Api;

/// <summary>
/// Verifies that application outcomes surface as the agreed ProblemDetails contract:
/// not found, conflict and validation map to 404, 409 and 400 with a stable error code.
/// </summary>
public sealed class ResultExtensionsTests
{
    [Fact]
    public void ToProblemResult_NotFound_MapsTo404()
    {
        var result = ToProblem(WalletErrors.WalletsNotFound);

        Assert.Equal(StatusCodes.Status404NotFound, result.StatusCode);
        Assert.Equal("Not found", Details(result).Title);
        Assert.Equal(WalletErrors.WalletsNotFound.Code, Details(result).Extensions["code"]);
        Assert.Contains("application/problem+json", result.ContentTypes);
    }

    [Fact]
    public void ToProblemResult_Conflict_MapsTo409()
    {
        var result = ToProblem(WalletErrors.BetAlreadySettled);

        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        Assert.Equal("Conflict", Details(result).Title);
        Assert.Equal(WalletErrors.BetAlreadySettled.Code, Details(result).Extensions["code"]);
    }

    [Fact]
    public void ToProblemResult_Forbidden_MapsTo403()
    {
        var result = ToProblem(WalletErrors.PlayerIdMismatch);

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal("Forbidden", Details(result).Title);
        Assert.Equal(WalletErrors.PlayerIdMismatch.Code, Details(result).Extensions["code"]);
    }

    [Fact]
    public void ToProblemResult_Validation_MapsTo400()
    {
        var result = ToProblem(new Error("invalid_amount", "Amount must be greater than zero.", ErrorType.Validation));

        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        Assert.Equal("Invalid request", Details(result).Title);
        Assert.Equal("invalid_amount", Details(result).Extensions["code"]);
    }

    private static ObjectResult ToProblem(Error error) =>
        Result<WalletTransactionResponse>.Failure(error).ToProblemResult(
            new TestController
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            });

    private static ProblemDetails Details(ObjectResult result) => (ProblemDetails)result.Value!;

    private sealed class TestController : ControllerBase;
}
