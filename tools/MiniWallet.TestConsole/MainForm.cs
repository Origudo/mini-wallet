using System.ComponentModel;
using MiniWallet.TestConsole.Api;
using MiniWallet.TestConsole.Auth;
using MiniWallet.TestConsole.Simulations;

namespace MiniWallet.TestConsole;

/// <summary>
/// Manual test console for the MiniWallet APIs: it holds one Keycloak-issued access token in memory,
/// shows a player's wallets and ledger, and fires configurable concurrent BET/WIN request batches.
/// </summary>
public sealed partial class MainForm : Form
{
    private const string DefaultUsersApiUrl = "http://localhost:5176";
    private const string DefaultWalletApiUrl = "http://localhost:5070";
    private const int MaxConcurrency = 500;

    private enum StatusKind
    {
        Info,
        Warning,
        Error
    }

    private readonly MiniWalletApiClient _api = new();
    private readonly BindingList<WalletDto> _wallets = new();
    private readonly BindingList<WalletTransactionDto> _transactions = new();
    private readonly BindingList<SimulationResult> _results = new();
    private readonly Dictionary<string, decimal> _knownBalances = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer _tokenTimer = new() { Interval = 1000 };
    private readonly Font _outcomeFont = new("Segoe UI", 9F, FontStyle.Bold);
    private readonly Font _valueFont = new("Segoe UI", 9F, FontStyle.Bold);

    private string? _accessToken;
    private KeycloakAccessToken? _token;
    private Guid? _playerId;

    private CancellationTokenSource? _runCancellation;
    private bool _isRunning;
    private string? _activeRun;

    private string? _lastRunCurrency;
    private decimal? _lastRunStartingBalance;
    private decimal _lastRunLedgerDelta;

    private bool _uiReady;

    // Header: endpoints, authentication, player.
    private TextBox _usersUrlBox = null!;
    private TextBox _walletUrlBox = null!;
    private TextBox _tokenBox = null!;
    private Button _useTokenButton = null!;
    private Button _signOutButton = null!;
    private Label _authStatusLabel = null!;
    private Label _tokenDetailsLabel = null!;
    private TextBox _playerIdBox = null!;
    private Button _resolvePlayerButton = null!;
    private Label _playerInfoLabel = null!;

    // Player & Wallet tab.
    private ComboBox _walletCurrencyFilter = null!;
    private NumericUpDown _historyTake = null!;
    private Button _refreshWalletsButton = null!;
    private Button _refreshTransactionsButton = null!;
    private DataGridView _walletsGrid = null!;
    private DataGridView _transactionsGrid = null!;

    // BET tab.
    private ComboBox _betCurrency = null!;
    private NumericUpDown _betAmount = null!;
    private NumericUpDown _betConcurrency = null!;
    private RadioButton _betUniqueReference = null!;
    private RadioButton _betReuseReference = null!;
    private TextBox _betReferencePrefix = null!;
    private TextBox _betSharedReference = null!;
    private Button _betGenerateReferenceButton = null!;
    private Button _startBetButton = null!;
    private Button _betCancelButton = null!;
    private Label _betRoleHintLabel = null!;
    private Label _betTotalLabel = null!;
    private Label _betSuccessLabel = null!;
    private Label _betRejectedLabel = null!;
    private Label _betCancelledLabel = null!;
    private Label _betElapsedLabel = null!;
    private DataGridView _betResultsGrid = null!;

    // WIN tab.
    private ComboBox _winCurrency = null!;
    private TextBox _winReference = null!;
    private NumericUpDown _winAmount = null!;
    private NumericUpDown _winConcurrency = null!;
    private Button _startWinButton = null!;
    private Button _winCancelButton = null!;
    private Label _winTargetLabel = null!;
    private Label _winRoleHintLabel = null!;
    private Label _winTotalLabel = null!;
    private Label _winSuccessLabel = null!;
    private Label _winRejectedLabel = null!;
    private Label _winCancelledLabel = null!;
    private Label _winElapsedLabel = null!;
    private DataGridView _winResultsGrid = null!;

    // Results tab.
    private TabControl _tabs = null!;
    private TabPage _resultsTab = null!;
    private Label _lastRunLabel = null!;
    private Label _verificationCurrencyLabel = null!;
    private Label _verificationStartLabel = null!;
    private Label _verificationDeltaLabel = null!;
    private Label _verificationExpectedLabel = null!;
    private Label _verificationActualLabel = null!;
    private Label _verificationDifferenceLabel = null!;
    private Label _verificationStatusLabel = null!;
    private Button _refreshBalanceButton = null!;
    private Button _refreshHistoryButton = null!;
    private Button _clearResultsButton = null!;
    private DataGridView _resultsGrid = null!;

    private ToolStripStatusLabel _statusLabel = null!;

    public MainForm()
    {
        BuildUi();

        _tokenTimer.Tick += (_, _) => UpdateTokenStatus();
        ApplyAuthState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _runCancellation?.Cancel();
            _tokenTimer.Dispose();
            _runCancellation?.Dispose();
            _outcomeFont.Dispose();
            _valueFont.Dispose();
            _api.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SetStatus(string message, StatusKind kind)
    {
        if (IsDisposed)
        {
            return;
        }

        _statusLabel.Text = message;
        _statusLabel.ForeColor = kind switch
        {
            StatusKind.Error => Color.Firebrick,
            StatusKind.Warning => Color.DarkGoldenrod,
            _ => Color.FromArgb(0, 90, 0)
        };
    }

    /// <summary>Recomputes which controls are usable from the token, its role and the run state.</summary>
    private void ApplyAuthState()
    {
        if (!_uiReady || IsDisposed)
        {
            return;
        }

        var authenticated = _token is not null && !_token.IsExpired;
        var isPlayer = authenticated && _token!.IsPlayer;
        var isAdmin = authenticated && _token!.IsAdmin;
        var canReadWallets = authenticated && (isPlayer || (isAdmin && _playerId is not null));

        _tokenBox.Enabled = !_isRunning;
        _useTokenButton.Enabled = !_isRunning;
        _signOutButton.Enabled = authenticated && !_isRunning;
        _usersUrlBox.Enabled = !_isRunning;
        _walletUrlBox.Enabled = !_isRunning;

        _playerIdBox.Enabled = authenticated && !_isRunning;
        _playerIdBox.ReadOnly = !isAdmin;
        _resolvePlayerButton.Enabled = authenticated && !_isRunning;

        _walletCurrencyFilter.Enabled = !_isRunning;
        _historyTake.Enabled = !_isRunning;
        _refreshWalletsButton.Enabled = !_isRunning && canReadWallets;
        _refreshTransactionsButton.Enabled = !_isRunning && canReadWallets;

        var betEditable = !_isRunning && isPlayer;
        _betCurrency.Enabled = betEditable;
        _betAmount.Enabled = betEditable;
        _betConcurrency.Enabled = betEditable;
        _betUniqueReference.Enabled = betEditable;
        _betReuseReference.Enabled = betEditable;
        _startBetButton.Enabled = betEditable;
        _betCancelButton.Enabled = _isRunning && _activeRun == "BET";
        _betRoleHintLabel.Text = isPlayer
            ? "BET requires the player role — the token matches. The wallet is always resolved from the token."
            : "BET requires the player role. Paste a player token to enable this tab.";

        var winEditable = !_isRunning && isAdmin;
        _winCurrency.Enabled = winEditable;
        _winReference.Enabled = winEditable;
        _winAmount.Enabled = winEditable;
        _winConcurrency.Enabled = winEditable;
        _startWinButton.Enabled = winEditable && _playerId is not null;
        _winCancelButton.Enabled = _isRunning && _activeRun == "WIN";
        _winRoleHintLabel.Text = isAdmin
            ? _playerId is null
                ? "Select the target player id in the Player panel. WIN requires the admin role."
                : "WIN requires the admin role — the token matches. Every request references the same BET."
            : "WIN requires the admin role. Paste an admin token to enable this tab.";

        _refreshBalanceButton.Enabled = !_isRunning && canReadWallets;
        _refreshHistoryButton.Enabled = !_isRunning && canReadWallets;
        _clearResultsButton.Enabled = !_isRunning;

        UpdateBetReferenceMode();
    }
}
