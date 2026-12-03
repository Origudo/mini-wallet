namespace MiniWallet.TestConsole.Api;

/// <summary>How a single HTTP call ended. Financial requests are never retried.</summary>
public enum ApiOutcome
{
    Success,
    HttpError,
    Cancelled,
    TimedOut,
    NetworkError
}

/// <summary>Typed result of one API call, including its status code and elapsed time.</summary>
public sealed class ApiResult<T>
{
    private ApiResult(
        ApiOutcome outcome,
        int statusCode,
        T? value,
        string code,
        string message,
        TimeSpan elapsed)
    {
        Outcome = outcome;
        StatusCode = statusCode;
        Value = value;
        Code = code;
        Message = message;
        Elapsed = elapsed;
    }

    public ApiOutcome Outcome { get; }

    public int StatusCode { get; }

    public T? Value { get; }

    /// <summary>The <c>code</c> extension of a ProblemDetails response, e.g. <c>bet_reference_exists</c>.</summary>
    public string Code { get; }

    public string Message { get; }

    public TimeSpan Elapsed { get; }

    public bool IsSuccess => Outcome == ApiOutcome.Success;

    public static ApiResult<T> Success(T value, int statusCode, TimeSpan elapsed) =>
        new(ApiOutcome.Success, statusCode, value, string.Empty, "OK", elapsed);

    public static ApiResult<T> Failure(
        ApiOutcome outcome,
        int statusCode,
        string code,
        string message,
        TimeSpan elapsed) =>
        new(outcome, statusCode, default, code, message, elapsed);
}
