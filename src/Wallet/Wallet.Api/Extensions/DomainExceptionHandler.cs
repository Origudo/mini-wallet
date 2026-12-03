using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Wallet.Domain.Common;

namespace Wallet.Api.Extensions;

/// <summary>Turns domain rule violations into a 400 ProblemDetails response.</summary>
public sealed class DomainExceptionHandler(ILogger<DomainExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not DomainException domainException)
        {
            return false;
        }

        logger.LogWarning(
            domainException,
            "Domain rule violation on {HttpMethod} {RequestPath} for subject {SubjectId}: {RuleCode}",
            httpContext.Request.Method,
            httpContext.Request.Path.Value,
            httpContext.User.FindFirst("sub")?.Value,
            "domain_rule_violation");

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid request",
            Detail = domainException.Message,
            Type = "https://httpstatuses.io/400"
        };
        problem.Extensions["code"] = "domain_rule_violation";
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);

        return true;
    }
}
