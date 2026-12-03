using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Wallet.Api.Controllers;

namespace Wallet.Api.Extensions;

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
            case nameof(WalletsController.RecordTransaction):
                SetRequestExamples(
                    operation,
                    ("bet", "BET (player): debits the caller's own wallet", BetRequest),
                    ("win", "WIN (admin): settles a bet on the player's wallet", WinRequest));
                SetResponseExample(
                    operation,
                    StatusCodes.Status201Created,
                    "bet",
                    "BET recorded. The ledger amount is negative.",
                    BetResponse);
                break;

            case nameof(WalletsController.GetMine):
                SetResponseExample(
                    operation,
                    StatusCodes.Status200OK,
                    "wallets",
                    "One wallet per supported currency",
                    WalletsResponse);
                break;

            case nameof(WalletsController.GetMyTransactions):
                SetResponseExample(
                    operation,
                    StatusCodes.Status200OK,
                    "history",
                    "Signed ledger entries, newest first",
                    HistoryResponse);
                break;
        }
    }

    private static void SetRequestExamples(
        OpenApiOperation operation,
        params (string Name, string Summary, string Json)[] examples)
    {
        var content = operation.RequestBody?.Content;
        if (content is null ||
            !content.TryGetValue(JsonContentType, out var media) ||
            media is null)
        {
            return;
        }

        AddExamples(media, examples);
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

        AddExamples(media, (name, summary, json));
    }

    private static void AddExamples(
        OpenApiMediaType media,
        params (string Name, string Summary, string Json)[] examples)
    {
        media.Examples ??= new Dictionary<string, IOpenApiExample>();

        foreach (var (name, summary, json) in examples)
        {
            media.Examples[name] = new OpenApiExample
            {
                Summary = summary,
                Value = JsonNode.Parse(json)
            };
        }
    }

    private const string BetRequest = """
        {
          "type": "BET",
          "currency": "USD",
          "amount": 10,
          "referenceId": "bet-10001"
        }
        """;

    private const string WinRequest = """
        {
          "type": "WIN",
          "currency": "USD",
          "amount": 20,
          "referenceId": "bet-10001",
          "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d"
        }
        """;

    private const string BetResponse = """
        {
          "id": "0e5f1c4a-9b3d-4f2a-8f61-2c7d9e0a1b44",
          "walletId": "b6a1f0c2-3d4e-4f5a-9b6c-7d8e9f0a1b2c",
          "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
          "currency": "USD",
          "type": "BET",
          "amount": -10.00000000,
          "balanceBefore": 100.00000000,
          "balanceAfter": 90.00000000,
          "referenceId": "bet-10001",
          "createdAt": "2026-12-03T09:15:00+00:00"
        }
        """;

    private const string WalletsResponse = """
        [
          {
            "id": "aa11b2c3-d4e5-4f60-8712-93a4b5c6d7e8",
            "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
            "currency": "BTC",
            "balance": 0.00000000,
            "createdAt": "2026-12-03T09:10:00+00:00",
            "updatedAt": "2026-12-03T09:10:00+00:00"
          },
          {
            "id": "bb22c3d4-e5f6-4a70-9823-a4b5c6d7e8f9",
            "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
            "currency": "EUR",
            "balance": 0.00000000,
            "createdAt": "2026-12-03T09:10:00+00:00",
            "updatedAt": "2026-12-03T09:10:00+00:00"
          },
          {
            "id": "b6a1f0c2-3d4e-4f5a-9b6c-7d8e9f0a1b2c",
            "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
            "currency": "USD",
            "balance": 90.00000000,
            "createdAt": "2026-12-03T09:10:00+00:00",
            "updatedAt": "2026-12-03T09:15:00+00:00"
          }
        ]
        """;

    private const string HistoryResponse = """
        [
          {
            "id": "0e5f1c4a-9b3d-4f2a-8f61-2c7d9e0a1b44",
            "walletId": "b6a1f0c2-3d4e-4f5a-9b6c-7d8e9f0a1b2c",
            "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
            "currency": "USD",
            "type": "BET",
            "amount": -10.00000000,
            "balanceBefore": 100.00000000,
            "balanceAfter": 90.00000000,
            "referenceId": "bet-10001",
            "createdAt": "2026-12-03T09:15:00+00:00"
          },
          {
            "id": "1f6a2d5b-0c4e-4a3b-9f72-3d8e0f1b2c55",
            "walletId": "b6a1f0c2-3d4e-4f5a-9b6c-7d8e9f0a1b2c",
            "playerId": "7c4d2f7a-1f2e-4a3b-9a55-5f0f0a1b2c3d",
            "currency": "USD",
            "type": "WIN",
            "amount": 20.00000000,
            "balanceBefore": 90.00000000,
            "balanceAfter": 110.00000000,
            "referenceId": "bet-10001",
            "createdAt": "2026-12-03T09:20:00+00:00"
          }
        ]
        """;
}
