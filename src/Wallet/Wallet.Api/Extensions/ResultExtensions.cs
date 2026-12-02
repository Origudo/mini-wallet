using Microsoft.AspNetCore.Mvc;
using Wallet.Application.Common;

namespace Wallet.Api.Extensions;

public static class ResultExtensions
{
    /// <summary>Maps an application error to a consistent ProblemDetails response.</summary>
    public static ObjectResult ToProblemResult<T>(this Result<T> result, ControllerBase controller)
        where T : class
    {
        var error = result.Error!;
        var statusCode = error.Type switch
        {
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = statusCode switch
            {
                StatusCodes.Status404NotFound => "Not found",
                StatusCodes.Status409Conflict => "Conflict",
                StatusCodes.Status403Forbidden => "Forbidden",
                _ => "Invalid request"
            },
            Detail = error.Message,
            Type = $"https://httpstatuses.io/{statusCode}"
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = controller.HttpContext.TraceIdentifier;

        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }
}
