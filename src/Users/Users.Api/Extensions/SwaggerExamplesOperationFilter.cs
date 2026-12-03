using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Users.Api.Controllers;

namespace Users.Api.Extensions;

/// <summary>
/// Adds request and response examples to the OpenAPI document. Examples are documentation only;
/// the application never reads them and the endpoint contracts are unchanged.
/// </summary>
internal sealed class SwaggerExamplesOperationFilter : IOperationFilter
{
    private const string JsonContentType = "application/json";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        switch (context.MethodInfo.Name)
        {
            case nameof(PlayersController.Create):
                SetRequestExample(operation, "create", "New player profile", CreateRequest);
                SetResponseExample(
                    operation,
                    StatusCodes.Status201Created,
                    "created",
                    "Profile created; wallets are provisioned asynchronously",
                    ProfileResponse);
                break;

            case nameof(PlayersController.UpdateMine):
                SetRequestExample(operation, "update", "Updated profile values", CreateRequest);
                SetResponseExample(
                    operation,
                    StatusCodes.Status200OK,
                    "updated",
                    "Profile updated",
                    ProfileResponse);
                break;

            case nameof(PlayersController.UpdateById):
                SetRequestExample(operation, "update", "Updated profile values", CreateRequest);
                SetResponseExample(
                    operation,
                    StatusCodes.Status200OK,
                    "updated",
                    "Profile updated",
                    ProfileResponse);
                break;

            case nameof(PlayersController.GetMine):
            case nameof(PlayersController.GetById):
                SetResponseExample(
                    operation,
                    StatusCodes.Status200OK,
                    "profile",
                    "The requested player profile",
                    ProfileResponse);
                break;
        }
    }

    private static void SetRequestExample(OpenApiOperation operation, string name, string summary, string json)
    {
        var content = operation.RequestBody?.Content;
        if (content is null ||
            !content.TryGetValue(JsonContentType, out var media) ||
            media is null)
        {
            return;
        }

        AddExample(media, name, summary, json);
    }

    private static void SetResponseExample(
        OpenApiOperation operation,
        int statusCode,
        string name,
        string summary,
        string json)
    {
        var responses = operation.Responses;
        if (responses is null ||
            !responses.TryGetValue(statusCode.ToString(CultureInfo.InvariantCulture), out var response) ||
            response is null)
        {
            return;
        }

        var content = response.Content;
        if (content is null ||
            !content.TryGetValue(JsonContentType, out var media) ||
            media is null)
        {
            return;
        }

        AddExample(media, name, summary, json);
    }

    private static void AddExample(OpenApiMediaType media, string name, string summary, string json)
    {
        media.Examples ??= new Dictionary<string, IOpenApiExample>();
        media.Examples[name] = new OpenApiExample
        {
            Summary = summary,
            Value = JsonNode.Parse(json)
        };
    }

    private const string CreateRequest = """
        {
          "displayName": "Test Player",
          "email": "player1@miniwallet.local"
        }
        """;

    private const string ProfileResponse = """
        {
          "id": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
          "displayName": "Test Player",
          "email": "player1@miniwallet.local",
          "createdAt": "2026-12-03T09:10:00+00:00",
          "updatedAt": "2026-12-03T09:10:00+00:00"
        }
        """;
}
