using System.Diagnostics;
using MiniWallet.TestConsole.Api;
using MiniWallet.TestConsole.Simulations;

namespace MiniWallet.TestConsole;

/// <summary>Concurrent BET/WIN simulations and the run summary they feed.</summary>
public sealed partial class MainForm
{
    private const int MaxReferenceLength = 128;

    private async void StartBetOnClick(object? sender, EventArgs e)
    {
        try
        {
            await RunBetSimulationAsync();
        }
        catch (Exception exception)
        {
            SetStatus($"BET simulation failed unexpectedly: {exception.Message}", StatusKind.Error);
        }
    }

    private async void StartWinOnClick(object? sender, EventArgs e)
    {
        try
        {
            await RunWinSimulationAsync();
        }
        catch (Exception exception)
        {
            SetStatus($"WIN simulation failed unexpectedly: {exception.Message}", StatusKind.Error);
        }
    }

    private void CancelRunOnClick(object? sender, EventArgs e)
    {
        try
        {
            _runCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run already completed; there is nothing left to cancel.
        }

        SetStatus("Cancellation requested. In-flight requests are aborted; nothing is retried.", StatusKind.Warning);
    }

    private async Task RunBetSimulationAsync()
    {
        if (_isRunning)
        {
            return;
        }

        if (!TryGetToken(out var token) || !TryGetWalletBaseUrl(out var walletBaseUrl))
        {
            return;
        }

        if (!_token!.IsPlayer)
        {
            SetStatus("BET requires the player role. Paste a token issued to a player account.", StatusKind.Warning);
            return;
        }

        var currency = _betCurrency.SelectedItem as string ?? "USD";
        var amount = _betAmount.Value;
        var concurrency = (int)_betConcurrency.Value;
        var reuseReference = _betReuseReference.Checked;
        var sharedReference = _betSharedReference.Text.Trim();
        var prefix = string.IsNullOrWhiteSpace(_betReferencePrefix.Text) ? "bet" : _betReferencePrefix.Text.Trim();

        if (reuseReference && sharedReference.Length == 0)
        {
            SetStatus("Enter the referenceId to reuse (or press Generate), or switch to unique references.", StatusKind.Warning);
            return;
        }

        if (reuseReference && sharedReference.Length > MaxReferenceLength)
        {
            SetStatus($"A referenceId cannot exceed {MaxReferenceLength} characters.", StatusKind.Warning);
            return;
        }

        var references = new List<string>(concurrency);
        for (var index = 0; index < concurrency; index++)
        {
            references.Add(reuseReference ? sharedReference : $"{prefix}-{Guid.NewGuid():N}");
        }

        if (references.Any(reference => reference.Length > MaxReferenceLength))
        {
            SetStatus($"A referenceId cannot exceed {MaxReferenceLength} characters. Shorten the prefix.", StatusKind.Warning);
            return;
        }

        // Capture a starting balance for the verification panel before the first request lands.
        if (!_knownBalances.ContainsKey(currency))
        {
            await LoadWalletsAsync();
        }

        BeginRun("BET", currency);
        SetStatus($"Sending {concurrency} concurrent BET request(s) in {currency}…", StatusKind.Info);

        var cancellationToken = _runCancellation!.Token;
        var progress = new Progress<SimulationResult>(AddResult);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var tasks = references
                .Select((reference, index) => RunBetRequestAsync(
                    walletBaseUrl, token, currency, amount, reference, index + 1, progress, cancellationToken))
                .ToArray();

            var results = await Task.WhenAll(tasks);
            stopwatch.Stop();

            UpdateBetSummary(results, stopwatch.Elapsed);
            UpdateLastRun(
                "BET",
                reuseReference ? $"shared reference '{sharedReference}'" : "unique references",
                results,
                stopwatch.Elapsed);

            var refreshed = await RefreshAfterRunAsync();
            var (succeeded, rejected, failed) = Summarize(results);
            SetStatus(
                $"BET run finished: {succeeded} accepted, {rejected} rejected, {failed} cancelled/error " +
                $"in {stopwatch.Elapsed.TotalMilliseconds:0} ms." +
                (refreshed ? " Balances and history refreshed." : " Balances and history could not be refreshed."),
                refreshed ? StatusKind.Info : StatusKind.Warning);
        }
        finally
        {
            EndRun();
        }
    }

    private async Task<SimulationResult> RunBetRequestAsync(
        string walletBaseUrl,
        string token,
        string currency,
        decimal amount,
        string referenceId,
        int index,
        IProgress<SimulationResult> progress,
        CancellationToken cancellationToken)
    {
        var request = new TransactionRequest("BET", currency, amount, referenceId);
        var result = await _api.RecordTransactionAsync(walletBaseUrl, token, request, cancellationToken);

        var row = CreateSimulationResult(index, "BET", currency, amount, referenceId, result);
        progress.Report(row);
        return row;
    }

    private async Task RunWinSimulationAsync()
    {
        if (_isRunning)
        {
            return;
        }

        if (!TryGetToken(out var token) || !TryGetWalletBaseUrl(out var walletBaseUrl))
        {
            return;
        }

        if (!_token!.IsAdmin)
        {
            SetStatus("WIN requires the admin role. Paste a token issued to an administrator.", StatusKind.Warning);
            return;
        }

        if (_playerId is not { } playerId)
        {
            SetStatus("Select the target player id in the Player panel before settling a BET.", StatusKind.Warning);
            return;
        }

        var currency = _winCurrency.SelectedItem as string ?? "USD";
        var referenceId = _winReference.Text.Trim();
        var amount = _winAmount.Value;
        var concurrency = (int)_winConcurrency.Value;

        if (referenceId.Length == 0)
        {
            SetStatus("Enter the referenceId of an existing BET. WIN never invents references.", StatusKind.Warning);
            return;
        }

        if (referenceId.Length > MaxReferenceLength)
        {
            SetStatus($"A referenceId cannot exceed {MaxReferenceLength} characters.", StatusKind.Warning);
            return;
        }

        if (!_knownBalances.ContainsKey(currency))
        {
            await LoadWalletsAsync();
        }

        BeginRun("WIN", currency);
        SetStatus($"Sending {concurrency} concurrent WIN request(s) for {currency} to player {playerId:D}…", StatusKind.Info);

        var cancellationToken = _runCancellation!.Token;
        var progress = new Progress<SimulationResult>(AddResult);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var tasks = Enumerable.Range(1, concurrency)
                .Select(index => RunWinRequestAsync(
                    walletBaseUrl, token, playerId, currency, amount, referenceId, index, progress, cancellationToken))
                .ToArray();

            var results = await Task.WhenAll(tasks);
            stopwatch.Stop();

            UpdateWinSummary(results, stopwatch.Elapsed);
            UpdateLastRun("WIN", $"same BET reference '{referenceId}'", results, stopwatch.Elapsed);

            var refreshed = await RefreshAfterRunAsync();
            var (succeeded, rejected, failed) = Summarize(results);
            SetStatus(
                $"WIN run finished: {succeeded} accepted, {rejected} rejected, {failed} cancelled/error " +
                $"in {stopwatch.Elapsed.TotalMilliseconds:0} ms." +
                (refreshed ? " Balances and history refreshed." : " Balances and history could not be refreshed."),
                refreshed ? StatusKind.Info : StatusKind.Warning);
        }
        finally
        {
            EndRun();
        }
    }

    private async Task<SimulationResult> RunWinRequestAsync(
        string walletBaseUrl,
        string token,
        Guid playerId,
        string currency,
        decimal amount,
        string referenceId,
        int index,
        IProgress<SimulationResult> progress,
        CancellationToken cancellationToken)
    {
        var request = new TransactionRequest("WIN", currency, amount, referenceId, playerId);
        var result = await _api.RecordTransactionAsync(walletBaseUrl, token, request, cancellationToken);

        var row = CreateSimulationResult(index, "WIN", currency, amount, referenceId, result);
        progress.Report(row);
        return row;
    }

    private static SimulationResult CreateSimulationResult(
        int index,
        string operation,
        string currency,
        decimal amount,
        string referenceId,
        ApiResult<WalletTransactionDto> result) =>
        new(
            index,
            operation,
            currency,
            amount,
            referenceId,
            result.Outcome,
            result.StatusCode,
            result.Code,
            result.Message,
            result.Elapsed,
            result.Value?.Amount,
            result.Value?.BalanceAfter);

    private void BeginRun(string operation, string currency)
    {
        _isRunning = true;
        _activeRun = operation;
        _runCancellation = new CancellationTokenSource();

        _results.Clear();
        _lastRunCurrency = currency;
        _lastRunStartingBalance = _knownBalances.TryGetValue(currency, out var balance) ? balance : null;
        _lastRunLedgerDelta = 0m;
        _lastRunLabel.Text = $"{operation} run in progress…";

        ResetVerification(currency);
        ResetCounters(operation);
        ApplyAuthState();
    }

    private void EndRun()
    {
        _isRunning = false;
        _activeRun = null;
        _runCancellation?.Dispose();
        _runCancellation = null;
        ApplyAuthState();
    }

    private void AddResult(SimulationResult result)
    {
        if (IsDisposed)
        {
            return;
        }

        _results.Add(result);
    }

    private async Task<bool> RefreshAfterRunAsync()
    {
        var walletsLoaded = await LoadWalletsAsync();
        var transactionsLoaded = walletsLoaded && await LoadTransactionsAsync();

        UpdateBalanceVerification();
        _tabs.SelectedTab = _resultsTab;
        return transactionsLoaded;
    }

    private static (int Succeeded, int Rejected, int Failed) Summarize(IReadOnlyList<SimulationResult> results)
    {
        var succeeded = results.Count(result => result.Outcome == ApiOutcome.Success);
        var rejected = results.Count(result => result.Outcome == ApiOutcome.HttpError);
        return (succeeded, rejected, results.Count - succeeded - rejected);
    }

    private void UpdateBetSummary(IReadOnlyList<SimulationResult> results, TimeSpan wallClock)
    {
        var (succeeded, rejected, failed) = Summarize(results);
        _betTotalLabel.Text = $"Total: {results.Count}";
        _betSuccessLabel.Text = $"Succeeded: {succeeded}";
        _betRejectedLabel.Text = $"Rejected: {rejected}";
        _betCancelledLabel.Text = $"Cancelled/error: {failed}";
        _betElapsedLabel.Text = $"Total execution: {wallClock.TotalMilliseconds:0} ms";
    }

    private void UpdateWinSummary(IReadOnlyList<SimulationResult> results, TimeSpan wallClock)
    {
        var (succeeded, rejected, failed) = Summarize(results);
        _winTotalLabel.Text = $"Total: {results.Count}";
        _winSuccessLabel.Text = $"Succeeded: {succeeded}";
        _winRejectedLabel.Text = $"Rejected: {rejected}";
        _winCancelledLabel.Text = $"Cancelled/error: {failed}";
        _winElapsedLabel.Text = $"Total execution: {wallClock.TotalMilliseconds:0} ms";
    }

    private void ResetCounters(string operation)
    {
        if (operation == "BET")
        {
            _betTotalLabel.Text = "Total: 0";
            _betSuccessLabel.Text = "Succeeded: 0";
            _betRejectedLabel.Text = "Rejected: 0";
            _betCancelledLabel.Text = "Cancelled/error: 0";
            _betElapsedLabel.Text = "Total execution: 0 ms";
            return;
        }

        _winTotalLabel.Text = "Total: 0";
        _winSuccessLabel.Text = "Succeeded: 0";
        _winRejectedLabel.Text = "Rejected: 0";
        _winCancelledLabel.Text = "Cancelled/error: 0";
        _winElapsedLabel.Text = "Total execution: 0 ms";
    }

    private void UpdateLastRun(
        string operation,
        string referenceDescription,
        IReadOnlyList<SimulationResult> results,
        TimeSpan wallClock)
    {
        var (succeeded, rejected, failed) = Summarize(results);

        _lastRunLedgerDelta = results
            .Where(result => result.Outcome == ApiOutcome.Success && result.LedgerAmount is not null)
            .Sum(result => result.LedgerAmount!.Value);

        var average = results.Count == 0 ? 0 : results.Average(result => result.Elapsed.TotalMilliseconds);
        var slowest = results.Count == 0 ? 0 : results.Max(result => result.Elapsed.TotalMilliseconds);

        _lastRunLabel.Text =
            $"{operation} · {referenceDescription} · {results.Count} request(s) · {succeeded} accepted · " +
            $"{rejected} rejected · {failed} cancelled/error · wall clock {wallClock.TotalMilliseconds:0} ms · " +
            $"avg {average:0} ms · slowest {slowest:0} ms";
    }
}
