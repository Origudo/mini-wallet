using System.Globalization;
using MiniWallet.TestConsole.Api;

namespace MiniWallet.TestConsole.Simulations;

/// <summary>One request of a simulation run, as shown in the results grid.</summary>
public sealed record SimulationResult(
    int Index,
    string Operation,
    string Currency,
    decimal Amount,
    string ReferenceId,
    ApiOutcome Outcome,
    int StatusCode,
    string Code,
    string Message,
    TimeSpan Elapsed,
    decimal? LedgerAmount,
    decimal? BalanceAfter)
{
    public string HttpStatus => StatusCode == 0 ? "—" : StatusCode.ToString(CultureInfo.InvariantCulture);

    public string Status => Outcome switch
    {
        ApiOutcome.Success => "Success",
        ApiOutcome.HttpError => "Rejected",
        ApiOutcome.Cancelled => "Cancelled",
        ApiOutcome.TimedOut => "Timed out",
        _ => "Network error"
    };

    public string ElapsedMilliseconds => Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);

    public string BalanceAfterText =>
        BalanceAfter?.ToString("0.########", CultureInfo.InvariantCulture) ?? string.Empty;
}
