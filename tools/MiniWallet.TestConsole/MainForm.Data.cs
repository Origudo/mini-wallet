using System.Globalization;
using MiniWallet.TestConsole.Api;
using MiniWallet.TestConsole.Auth;

namespace MiniWallet.TestConsole;

/// <summary>Authentication, player lookup, wallet/history loading and balance verification.</summary>
public sealed partial class MainForm
{
    private void UpdateTokenStatus()
    {
        if (!_uiReady)
        {
            return;
        }

        if (_token is null)
        {
            _authStatusLabel.Text = "Not authenticated";
            _authStatusLabel.ForeColor = SystemColors.ControlText;
            _tokenDetailsLabel.Text = "Paste a token issued by Keycloak (realm miniwallet).";
            return;
        }

        var remaining = _token.ExpiresAt is { } expiry ? expiry - DateTimeOffset.UtcNow : (TimeSpan?)null;

        if (remaining is { } left && left <= TimeSpan.Zero)
        {
            _authStatusLabel.Text = $"Token expired ({_token.DisplayName})";
            _authStatusLabel.ForeColor = Color.Firebrick;
        }
        else
        {
            _authStatusLabel.Text = $"Authenticated as {_token.DisplayName}";
            _authStatusLabel.ForeColor = Color.DarkGreen;
        }

        _tokenDetailsLabel.Text =
            $"Roles: {_token.RoleSummary}  •  {DescribeExpiry(remaining)}  •  sub: {_token.Subject}";

        ApplyAuthState();
    }

    private static string DescribeExpiry(TimeSpan? remaining)
    {
        if (remaining is not { } span)
        {
            return "expiry not present in token";
        }

        return span <= TimeSpan.Zero
            ? "expired"
            : $"expires in {(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }

    private void UseTokenOnClick(object? sender, EventArgs e)
    {
        var normalized = KeycloakAccessToken.Normalize(_tokenBox.Text);

        // The token is never shown again: clear the input as soon as it is read.
        _tokenBox.Clear();

        if (normalized.Length == 0)
        {
            SetStatus("Paste the access token before selecting 'Use token'.", StatusKind.Warning);
            return;
        }

        if (!KeycloakAccessToken.TryParse(normalized, out var token, out var error))
        {
            _token = null;
            _accessToken = null;
            _tokenTimer.Stop();
            _tokenDetailsLabel.Text = string.Empty;
            _authStatusLabel.Text = "Not authenticated";
            _authStatusLabel.ForeColor = Color.Firebrick;
            SetStatus(error, StatusKind.Error);
            ApplyAuthState();
            return;
        }

        _token = token;
        _accessToken = normalized;

        // A player's wallet is always resolved from the token, so a previously entered admin-side id must not leak
        // into the UI. The id is re-discovered by Resolve or by the first wallet load.
        if (token.IsPlayer)
        {
            _playerId = null;
            if (_playerIdBox.TextLength > 0)
            {
                _playerIdBox.Clear();
            }
            else
            {
                _winTargetLabel.Text = "Target player: (none selected)";
            }
        }

        _tokenTimer.Start();
        UpdateTokenStatus();
        ApplyAuthState();

        SetStatus(
            token.IsPlayer || token.IsAdmin
                ? $"Token accepted. Roles: {token.RoleSummary}."
                : "Token accepted, but it carries neither the 'player' nor the 'admin' role; API calls will be rejected.",
            token.IsPlayer || token.IsAdmin ? StatusKind.Info : StatusKind.Warning);
    }

    private void SignOutOnClick(object? sender, EventArgs e)
    {
        _tokenTimer.Stop();
        _token = null;
        _accessToken = null;
        _tokenBox.Clear();
        _tokenDetailsLabel.Text = "Paste a token issued by Keycloak (realm miniwallet).";
        _authStatusLabel.Text = "Not authenticated";
        _authStatusLabel.ForeColor = SystemColors.ControlText;
        ClearWalletData();
        SetStatus("Signed out. The token was discarded from memory.", StatusKind.Info);
        ApplyAuthState();
    }

    private void PlayerIdChanged(object? sender, EventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        var text = _playerIdBox.Text.Trim();
        _playerId = Guid.TryParse(text, out var playerId) ? playerId : null;
        _winTargetLabel.Text = _playerId is { } selected
            ? $"Target player: {selected:D}"
            : "Target player: (none selected)";

        if (text.Length > 0 && _playerId is null)
        {
            _playerInfoLabel.Text = "The player id is not a valid GUID.";
        }

        ApplyAuthState();
    }

    private void SetPlayerId(Guid playerId, string? details)
    {
        _playerId = playerId;
        var text = playerId.ToString("D");
        if (!string.Equals(_playerIdBox.Text, text, StringComparison.OrdinalIgnoreCase))
        {
            _playerIdBox.Text = text;
        }

        _winTargetLabel.Text = $"Target player: {text}";
        if (details is not null)
        {
            _playerInfoLabel.Text = details;
        }

        ApplyAuthState();
    }

    private async void ResolvePlayerOnClick(object? sender, EventArgs e)
    {
        try
        {
            if (!TryGetToken(out var token) || !TryGetUsersBaseUrl(out var usersBaseUrl))
            {
                return;
            }

            if (_token!.IsPlayer)
            {
                var result = await _api.GetMyProfileAsync(usersBaseUrl, token, CancellationToken.None);
                if (!result.IsSuccess)
                {
                    SetStatus(
                        $"Player profile unavailable ({DescribeFailure(result)}). Create it through the Users API first.",
                        StatusKind.Error);
                    return;
                }

                var profile = result.Value!;
                SetPlayerId(profile.Id, $"{profile.DisplayName} <{profile.Email}>");
                SetStatus($"Player profile loaded: {profile.DisplayName}.", StatusKind.Info);
                return;
            }

            if (_token.IsAdmin)
            {
                if (_playerId is not { } playerId)
                {
                    SetStatus("Enter the player id (GUID) to look up.", StatusKind.Warning);
                    return;
                }

                var result = await _api.GetPlayerAsync(usersBaseUrl, token, playerId, CancellationToken.None);
                if (!result.IsSuccess)
                {
                    SetStatus($"Player lookup failed ({DescribeFailure(result)}).", StatusKind.Error);
                    return;
                }

                var profile = result.Value!;
                SetPlayerId(profile.Id, $"{profile.DisplayName} <{profile.Email}>");
                SetStatus($"Player profile loaded: {profile.DisplayName}.", StatusKind.Info);
                return;
            }

            SetStatus("The token carries neither the 'player' nor the 'admin' role.", StatusKind.Warning);
        }
        catch (Exception exception)
        {
            SetStatus($"Player lookup failed: {exception.Message}", StatusKind.Error);
        }
        finally
        {
            ApplyAuthState();
        }
    }

    private async void RefreshWalletsOnClick(object? sender, EventArgs e)
    {
        try
        {
            await LoadWalletsAsync();
        }
        catch (Exception exception)
        {
            SetStatus($"Balance refresh failed: {exception.Message}", StatusKind.Error);
        }
    }

    private async void RefreshTransactionsOnClick(object? sender, EventArgs e)
    {
        try
        {
            await LoadTransactionsAsync();
        }
        catch (Exception exception)
        {
            SetStatus($"Transaction refresh failed: {exception.Message}", StatusKind.Error);
        }
    }

    private async Task<bool> LoadWalletsAsync()
    {
        if (!TryGetToken(out var token) || !TryGetWalletBaseUrl(out var walletBaseUrl))
        {
            return false;
        }

        ApiResult<List<WalletDto>> result;
        if (_token!.IsPlayer)
        {
            result = await _api.GetMyWalletsAsync(walletBaseUrl, token, CancellationToken.None);
        }
        else if (_token.IsAdmin && _playerId is { } playerId)
        {
            result = await _api.GetWalletsAsync(walletBaseUrl, token, playerId, CancellationToken.None);
        }
        else
        {
            SetStatus(
                _token.IsAdmin
                    ? "Enter the target player id (or resolve it) before loading wallets."
                    : "This operation requires the player or admin role.",
                StatusKind.Warning);
            return false;
        }

        if (!result.IsSuccess)
        {
            SetStatus($"Wallet request failed ({DescribeFailure(result)}).", StatusKind.Error);
            return false;
        }

        var wallets = result.Value ?? [];
        ReplaceWallets(wallets);

        if (_token.IsPlayer && _playerId is null && wallets.Count > 0)
        {
            SetPlayerId(wallets[0].PlayerId, "Player id discovered from the wallets response.");
        }

        SetStatus($"Loaded {wallets.Count} wallet(s) in {result.Elapsed.TotalMilliseconds:0} ms.", StatusKind.Info);
        return true;
    }

    private void ReplaceWallets(IReadOnlyList<WalletDto> wallets)
    {
        _wallets.RaiseListChangedEvents = false;
        _wallets.Clear();
        _knownBalances.Clear();

        foreach (var wallet in wallets)
        {
            _wallets.Add(wallet);
            _knownBalances[wallet.Currency] = wallet.Balance;
        }

        _wallets.RaiseListChangedEvents = true;
        _wallets.ResetBindings();
    }

    private async Task<bool> LoadTransactionsAsync()
    {
        if (!TryGetToken(out var token) || !TryGetWalletBaseUrl(out var walletBaseUrl))
        {
            return false;
        }

        var currency = SelectedCurrencyFilter();
        var take = (int)_historyTake.Value;

        ApiResult<List<WalletTransactionDto>> result;
        if (_token!.IsPlayer)
        {
            result = await _api.GetMyTransactionsAsync(walletBaseUrl, token, currency, take, CancellationToken.None);
        }
        else if (_token.IsAdmin && _playerId is { } playerId)
        {
            result = await _api.GetTransactionsAsync(walletBaseUrl, token, playerId, currency, take, CancellationToken.None);
        }
        else
        {
            SetStatus(
                _token.IsAdmin
                    ? "Enter the target player id (or resolve it) before loading transactions."
                    : "This operation requires the player or admin role.",
                StatusKind.Warning);
            return false;
        }

        if (!result.IsSuccess)
        {
            SetStatus($"Transaction request failed ({DescribeFailure(result)}).", StatusKind.Error);
            return false;
        }

        var transactions = result.Value ?? [];
        _transactions.RaiseListChangedEvents = false;
        _transactions.Clear();
        foreach (var transaction in transactions)
        {
            _transactions.Add(transaction);
        }

        _transactions.RaiseListChangedEvents = true;
        _transactions.ResetBindings();

        SetStatus($"Loaded {transactions.Count} transaction(s) in {result.Elapsed.TotalMilliseconds:0} ms.", StatusKind.Info);
        return true;
    }

    private void ResetVerification(string? currency)
    {
        _verificationCurrencyLabel.Text = currency ?? "—";
        _verificationStartLabel.Text = "—";
        _verificationDeltaLabel.Text = "—";
        _verificationExpectedLabel.Text = "—";
        _verificationActualLabel.Text = "—";
        _verificationDifferenceLabel.Text = "—";
        _verificationStatusLabel.Text = currency is null ? "Not run" : "Running…";
        _verificationStatusLabel.ForeColor = SystemColors.ControlText;
    }

    private void UpdateBalanceVerification()
    {
        if (_lastRunCurrency is not { } currency)
        {
            return;
        }

        var actual = _knownBalances.TryGetValue(currency, out var balance) ? balance : (decimal?)null;
        var expected = _lastRunStartingBalance is { } start ? start + _lastRunLedgerDelta : (decimal?)null;

        _verificationCurrencyLabel.Text = currency;
        _verificationStartLabel.Text = FormatAmount(_lastRunStartingBalance);
        _verificationDeltaLabel.Text = FormatSigned(_lastRunLedgerDelta);
        _verificationExpectedLabel.Text = FormatAmount(expected);
        _verificationActualLabel.Text = FormatAmount(actual);

        if (expected is not null && actual is not null)
        {
            var difference = actual.Value - expected.Value;
            _verificationDifferenceLabel.Text = FormatSigned(difference);
            var matches = difference == 0m;
            _verificationStatusLabel.Text = matches ? "Match" : "Mismatch";
            _verificationStatusLabel.ForeColor = matches ? Color.DarkGreen : Color.Firebrick;
            return;
        }

        _verificationDifferenceLabel.Text = "—";
        _verificationStatusLabel.Text = expected is null
            ? "Starting balance unknown"
            : "Actual balance unavailable";
        _verificationStatusLabel.ForeColor = Color.DarkGoldenrod;
    }

    private static string FormatAmount(decimal? amount) =>
        amount?.ToString("0.########", CultureInfo.InvariantCulture) ?? "—";

    private static string FormatSigned(decimal amount) =>
        amount.ToString("+0.########;-0.########;0", CultureInfo.InvariantCulture);

    private void ClearWalletData()
    {
        _wallets.Clear();
        _transactions.Clear();
        _knownBalances.Clear();
    }

    private void ClearResultsOnClick(object? sender, EventArgs e)
    {
        _results.Clear();
        _lastRunCurrency = null;
        _lastRunStartingBalance = null;
        _lastRunLedgerDelta = 0m;
        _lastRunLabel.Text = "No simulation has been run yet.";
        ResetVerification(null);
        SetStatus("Results cleared.", StatusKind.Info);
    }

    private void GenerateSharedReferenceOnClick(object? sender, EventArgs e) =>
        _betSharedReference.Text = $"bet-{Guid.NewGuid():N}";

    private void UpdateBetReferenceMode()
    {
        if (!_uiReady)
        {
            return;
        }

        var editable = !_isRunning && _token is { IsExpired: false } token && token.IsPlayer;
        var shared = _betReuseReference.Checked;

        _betReferencePrefix.Enabled = editable && !shared;
        _betSharedReference.Enabled = editable && shared;
        _betGenerateReferenceButton.Enabled = editable && shared;
    }

    private string? SelectedCurrencyFilter() =>
        _walletCurrencyFilter.SelectedItem is string value && value != AllCurrencies ? value : null;

    private bool TryGetToken(out string token)
    {
        token = _accessToken ?? string.Empty;

        if (_token is null || _accessToken is null)
        {
            SetStatus("Paste a Keycloak access token in the Authentication panel first.", StatusKind.Warning);
            return false;
        }

        if (_token.IsExpired)
        {
            SetStatus("The access token has expired. Paste a freshly issued token.", StatusKind.Error);
            return false;
        }

        return true;
    }

    private bool TryGetUsersBaseUrl(out string url) =>
        TryGetBaseUrl(_usersUrlBox, "Users API", out url);

    private bool TryGetWalletBaseUrl(out string url) =>
        TryGetBaseUrl(_walletUrlBox, "Wallet API", out url);

    private bool TryGetBaseUrl(TextBox box, string name, out string url)
    {
        url = box.Text.Trim();

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return true;
        }

        SetStatus($"{name} base URL must be an absolute http:// or https:// URL.", StatusKind.Error);
        return false;
    }

    private static string DescribeFailure<T>(ApiResult<T> result) =>
        string.IsNullOrEmpty(result.Code) ? result.Message : $"{result.Code}: {result.Message}";
}
