using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Wallet.Api.Extensions;
using Wallet.Domain.Common;

namespace Wallet.Tests.Api;

/// <summary>
/// Verifies the HTTP contract for domain rule violations: a 400 ProblemDetails with a
/// stable error code, and no interference with exceptions the handler does not own.
/// </summary>
public sealed class DomainExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_WithDomainException_ReturnsBadRequestProblemDetails()
    {
        var handler = new DomainExceptionHandler(NullLogger<DomainExceptionHandler>.Instance);
        var context = NewContext();

        var handled = await handler.TryHandleAsync(
            context,
            new DomainException("Wallet balance cannot become negative."),
            default);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);

        using var document = JsonDocument.Parse(await ReadBodyAsync(context));
        var problem = document.RootElement;
        Assert.Equal(400, Property(problem, "status").GetInt32());
        Assert.Equal("Invalid request", Property(problem, "title").GetString());
        Assert.Equal("Wallet balance cannot become negative.", Property(problem, "detail").GetString());
        Assert.Equal("domain_rule_violation", Property(problem, "code").GetString());
        Assert.Equal(context.TraceIdentifier, Property(problem, "traceId").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_WithOtherException_LeavesTheResponseUntouched()
    {
        var handler = new DomainExceptionHandler(NullLogger<DomainExceptionHandler>.Instance);
        var context = NewContext();

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("boom"), default);

        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Empty(await ReadBodyAsync(context));
    }

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider()
        };
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> ReadBodyAsync(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static JsonElement Property(JsonElement problem, string name) =>
        problem.EnumerateObject()
            .Single(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            .Value;
}
