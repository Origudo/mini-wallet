using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MiniWallet.TestConsole.Api;

/// <summary>
/// Thin HTTP facade over the Users and Wallet APIs. A single <see cref="HttpClient"/> instance is shared by
/// every request (including all requests of a concurrent simulation) so connections are reused. Nothing is
/// retried: a failed financial request is reported exactly as the API answered it.
/// </summary>
public sealed class MiniWalletApiClient : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public MiniWalletApiClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = int.MaxValue
        };

        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Per-request timeout; applied with a linked token so the caller can still cancel earlier.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public Task<ApiResult<PlayerProfileDto>> GetMyProfileAsync(
        string usersBaseUrl,
        string accessToken,
        CancellationToken cancellationToken) =>
        SendAsync<PlayerProfileDto>(
            HttpMethod.Get,
            BuildUri(usersBaseUrl, "api/v1/players/me"),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<PlayerProfileDto>> GetPlayerAsync(
        string usersBaseUrl,
        string accessToken,
        Guid playerId,
        CancellationToken cancellationToken) =>
        SendAsync<PlayerProfileDto>(
            HttpMethod.Get,
            BuildUri(usersBaseUrl, $"api/v1/players/{playerId:D}"),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<List<WalletDto>>> GetMyWalletsAsync(
        string walletBaseUrl,
        string accessToken,
        CancellationToken cancellationToken) =>
        SendAsync<List<WalletDto>>(
            HttpMethod.Get,
            BuildUri(walletBaseUrl, "api/v1/wallets/me"),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<List<WalletDto>>> GetWalletsAsync(
        string walletBaseUrl,
        string accessToken,
        Guid playerId,
        CancellationToken cancellationToken) =>
        SendAsync<List<WalletDto>>(
            HttpMethod.Get,
            BuildUri(walletBaseUrl, $"api/v1/wallets/{playerId:D}"),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<List<WalletTransactionDto>>> GetMyTransactionsAsync(
        string walletBaseUrl,
        string accessToken,
        string? currency,
        int take,
        CancellationToken cancellationToken) =>
        SendAsync<List<WalletTransactionDto>>(
            HttpMethod.Get,
            BuildUri(walletBaseUrl, WithQuery("api/v1/wallets/me/transactions", currency, take)),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<List<WalletTransactionDto>>> GetTransactionsAsync(
        string walletBaseUrl,
        string accessToken,
        Guid playerId,
        string? currency,
        int take,
        CancellationToken cancellationToken) =>
        SendAsync<List<WalletTransactionDto>>(
            HttpMethod.Get,
            BuildUri(walletBaseUrl, WithQuery($"api/v1/wallets/{playerId:D}/transactions", currency, take)),
            accessToken,
            body: null,
            cancellationToken);

    public Task<ApiResult<WalletTransactionDto>> RecordTransactionAsync(
        string walletBaseUrl,
        string accessToken,
        TransactionRequest request,
        CancellationToken cancellationToken) =>
        SendAsync<WalletTransactionDto>(
            HttpMethod.Post,
            BuildUri(walletBaseUrl, "api/v1/wallets/transactions"),
            accessToken,
            request,
            cancellationToken);

    public void Dispose() => _http.Dispose();

    private async Task<ApiResult<T>> SendAsync<T>(
        HttpMethod method,
        Uri uri,
        string accessToken,
        object? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: SerializerOptions);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            var payload = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            stopwatch.Stop();
            var statusCode = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                var (code, message) = DescribeProblem(statusCode, payload);
                return ApiResult<T>.Failure(ApiOutcome.HttpError, statusCode, code, message, stopwatch.Elapsed);
            }

            if (string.IsNullOrWhiteSpace(payload))
            {
                return ApiResult<T>.Failure(
                    ApiOutcome.HttpError,
                    statusCode,
                    "empty_response",
                    "The API returned an empty response body.",
                    stopwatch.Elapsed);
            }

            try
            {
                var value = JsonSerializer.Deserialize<T>(payload, SerializerOptions);
                return value is null
                    ? ApiResult<T>.Failure(
                        ApiOutcome.HttpError,
                        statusCode,
                        "empty_response",
                        "The API returned an empty response body.",
                        stopwatch.Elapsed)
                    : ApiResult<T>.Success(value, statusCode, stopwatch.Elapsed);
            }
            catch (JsonException)
            {
                return ApiResult<T>.Failure(
                    ApiOutcome.HttpError,
                    statusCode,
                    "invalid_response",
                    "The API response could not be parsed as JSON.",
                    stopwatch.Elapsed);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return ApiResult<T>.Failure(
                ApiOutcome.Cancelled,
                0,
                "cancelled",
                "The request was cancelled before the API answered.",
                stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return ApiResult<T>.Failure(
                ApiOutcome.TimedOut,
                0,
                "timeout",
                $"No response within {RequestTimeout.TotalSeconds:0} seconds.",
                stopwatch.Elapsed);
        }
        catch (HttpRequestException exception)
        {
            stopwatch.Stop();
            return ApiResult<T>.Failure(ApiOutcome.NetworkError, 0, "network_error", exception.Message, stopwatch.Elapsed);
        }
    }

    /// <summary>Reads the ProblemDetails/ValidationProblemDetails body into a user-facing message.</summary>
    private static (string Code, string Message) DescribeProblem(int statusCode, string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return (string.Empty, $"HTTP {statusCode} with an empty response body.");
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Object)
            {
                var code = ReadString(root, "code") ?? string.Empty;
                var message = ReadValidationErrors(root)
                    ?? ReadString(root, "detail")
                    ?? ReadString(root, "title");

                if (!string.IsNullOrWhiteSpace(message))
                {
                    return (code, message);
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to the raw-body description below.
        }

        var trimmed = payload.Length > 300 ? payload[..300] + "…" : payload;
        return (string.Empty, $"HTTP {statusCode}: {trimmed}");
    }

    private static string? ReadValidationErrors(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var messages = new List<string>();
        foreach (var field in errors.EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var entry in field.Value.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } text)
                {
                    messages.Add($"{field.Name}: {text}");
                }
            }
        }

        return messages.Count == 0 ? null : string.Join("; ", messages);
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string WithQuery(string path, string? currency, int take)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(currency))
        {
            query.Add($"currency={Uri.EscapeDataString(currency)}");
        }

        query.Add($"take={take}");
        return $"{path}?{string.Join("&", query)}";
    }

    private static Uri BuildUri(string baseUrl, string relative)
    {
        var root = new Uri(baseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        return new Uri(root, relative.TrimStart('/'));
    }
}
