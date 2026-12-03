using MiniWallet.TestConsole.Api;
using MiniWallet.TestConsole.Simulations;

namespace MiniWallet.TestConsole;

/// <summary>Window layout. Built in code to keep the utility free of designer artifacts.</summary>
public sealed partial class MainForm
{
    private const string AllCurrencies = "(all currencies)";
    private static readonly string[] SupportedCurrencies = ["USD", "EUR", "BTC"];

    private void BuildUi()
    {
        SuspendLayout();

        Text = "MiniWallet Test Console";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1120, 740);
        Size = new Size(1360, 900);
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9F);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8, 8, 8, 0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 172));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildTabs(), 0, 1);
        root.Controls.Add(BuildStatusStrip(), 0, 2);
        Controls.Add(root);

        WireEvents();
        _uiReady = true;
        ResumeLayout(performLayout: true);
    }

    private void WireEvents()
    {
        _useTokenButton.Click += UseTokenOnClick;
        _signOutButton.Click += SignOutOnClick;
        _playerIdBox.TextChanged += PlayerIdChanged;
        _resolvePlayerButton.Click += ResolvePlayerOnClick;

        _refreshWalletsButton.Click += RefreshWalletsOnClick;
        _refreshTransactionsButton.Click += RefreshTransactionsOnClick;

        _betUniqueReference.CheckedChanged += (_, _) => UpdateBetReferenceMode();
        _betReuseReference.CheckedChanged += (_, _) => UpdateBetReferenceMode();
        _betGenerateReferenceButton.Click += GenerateSharedReferenceOnClick;
        _startBetButton.Click += StartBetOnClick;
        _betCancelButton.Click += CancelRunOnClick;

        _startWinButton.Click += StartWinOnClick;
        _winCancelButton.Click += CancelRunOnClick;

        _refreshBalanceButton.Click += RefreshWalletsOnClick;
        _refreshHistoryButton.Click += RefreshTransactionsOnClick;
        _clearResultsButton.Click += ClearResultsOnClick;
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        header.Controls.Add(BuildEndpointsGroup(), 0, 0);
        header.Controls.Add(BuildAuthenticationGroup(), 1, 0);
        header.Controls.Add(BuildPlayerGroup(), 2, 0);
        return header;
    }

    private GroupBox BuildEndpointsGroup()
    {
        var table = CreateFillTable(columns: 2, rows: 3);
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _usersUrlBox = CreateTextBox("Users API base URL");
        _usersUrlBox.Text = DefaultUsersApiUrl;
        _walletUrlBox = CreateTextBox("Wallet API base URL");
        _walletUrlBox.Text = DefaultWalletApiUrl;

        table.Controls.Add(CreateLabel("Users API"), 0, 0);
        table.Controls.Add(_usersUrlBox, 1, 0);
        table.Controls.Add(CreateLabel("Wallet API"), 0, 1);
        table.Controls.Add(_walletUrlBox, 1, 1);

        var hint = CreateHint("Tokens are issued by Keycloak and pasted below; this tool never starts a login flow.");
        table.Controls.Add(hint, 0, 2);
        table.SetColumnSpan(hint, 2);

        var group = CreateFilledGroup("API endpoints", table);
        group.Margin = new Padding(0, 0, 6, 0);
        return group;
    }

    private GroupBox BuildAuthenticationGroup()
    {
        var table = CreateFillTable(columns: 2, rows: 4);
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _tokenBox = CreateTextBox("Paste the Keycloak access token (JWT)");
        _tokenBox.UseSystemPasswordChar = true;
        table.Controls.Add(_tokenBox, 0, 0);
        table.SetColumnSpan(_tokenBox, 2);

        _useTokenButton = CreateButton("Use token", null);
        _signOutButton = CreateButton("Sign out", null);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 2)
        };
        buttons.Controls.Add(_useTokenButton);
        buttons.Controls.Add(_signOutButton);
        table.Controls.Add(buttons, 0, 1);
        table.SetColumnSpan(buttons, 2);

        _authStatusLabel = new Label
        {
            Text = "Not authenticated",
            AutoSize = true,
            Font = _valueFont,
            Margin = new Padding(3, 4, 3, 0)
        };
        table.Controls.Add(_authStatusLabel, 0, 2);
        table.SetColumnSpan(_authStatusLabel, 2);

        _tokenDetailsLabel = CreateHint("Paste a token issued by Keycloak (realm miniwallet).");
        table.Controls.Add(_tokenDetailsLabel, 0, 3);
        table.SetColumnSpan(_tokenDetailsLabel, 2);

        var group = CreateFilledGroup("Authentication", table);
        group.Margin = new Padding(0, 0, 6, 0);
        return group;
    }

    private GroupBox BuildPlayerGroup()
    {
        var table = CreateFillTable(columns: 2, rows: 3);
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _playerIdBox = CreateTextBox("Player id (GUID)");
        _resolvePlayerButton = CreateButton("Resolve", null);

        table.Controls.Add(CreateLabel("Player ID"), 0, 0);
        table.Controls.Add(_playerIdBox, 1, 0);
        table.Controls.Add(_resolvePlayerButton, 1, 1);

        _playerInfoLabel = CreateHint("Player tokens resolve their own profile; admins look up any player id.");
        table.Controls.Add(_playerInfoLabel, 0, 2);
        table.SetColumnSpan(_playerInfoLabel, 2);

        return CreateFilledGroup("Player", table);
    }

    private TabControl BuildTabs()
    {
        _tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 6) };

        _resultsTab = CreateTabPage("Results");
        BuildResultsTab(_resultsTab);

        _tabs.TabPages.Add(BuildWalletTab());
        _tabs.TabPages.Add(BuildBetTab());
        _tabs.TabPages.Add(BuildWinTab());
        _tabs.TabPages.Add(_resultsTab);
        return _tabs;
    }

    private TabPage BuildWalletTab()
    {
        var page = CreateTabPage("Player & Wallet");

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 196));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 4)
        };

        _walletCurrencyFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 160,
            Margin = new Padding(3, 3, 16, 3)
        };
        _walletCurrencyFilter.Items.AddRange([AllCurrencies, .. SupportedCurrencies]);
        _walletCurrencyFilter.SelectedIndex = 0;

        _historyTake = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 200,
            Value = 50,
            Width = 70,
            Margin = new Padding(3, 3, 16, 3)
        };

        _refreshWalletsButton = CreateButton("Refresh balances", null);
        _refreshTransactionsButton = CreateButton("Refresh transactions", null);

        toolbar.Controls.Add(CreateLabel("Currency"));
        toolbar.Controls.Add(_walletCurrencyFilter);
        toolbar.Controls.Add(CreateLabel("History take"));
        toolbar.Controls.Add(_historyTake);
        toolbar.Controls.Add(_refreshWalletsButton);
        toolbar.Controls.Add(_refreshTransactionsButton);

        _walletsGrid = CreateGrid();
        AddColumn(_walletsGrid, "Currency", nameof(WalletDto.Currency), width: 90);
        AddColumn(_walletsGrid, "Balance", nameof(WalletDto.Balance), width: 170, format: "0.########",
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(_walletsGrid, "Player ID", nameof(WalletDto.PlayerId), width: 300);
        AddColumn(_walletsGrid, "Updated (UTC)", nameof(WalletDto.UpdatedAt), width: 200, format: "yyyy-MM-dd HH:mm:ss");
        _walletsGrid.DataSource = _wallets;

        _transactionsGrid = CreateGrid();
        AddColumn(_transactionsGrid, "Created (UTC)", nameof(WalletTransactionDto.CreatedAt), width: 170, format: "yyyy-MM-dd HH:mm:ss");
        AddColumn(_transactionsGrid, "Type", nameof(WalletTransactionDto.Type), width: 70);
        AddColumn(_transactionsGrid, "Currency", nameof(WalletTransactionDto.Currency), width: 80);
        AddColumn(_transactionsGrid, "Amount", nameof(WalletTransactionDto.Amount), width: 140, format: "+0.########;-0.########;0",
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(_transactionsGrid, "Balance before", nameof(WalletTransactionDto.BalanceBefore), width: 140, format: "0.########",
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(_transactionsGrid, "Balance after", nameof(WalletTransactionDto.BalanceAfter), width: 140, format: "0.########",
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(_transactionsGrid, "Reference", nameof(WalletTransactionDto.ReferenceId), fillWeight: 100);
        _transactionsGrid.DataSource = _transactions;

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(CreateFilledGroup("Balances (one wallet per currency)", _walletsGrid), 0, 1);
        layout.Controls.Add(CreateFilledGroup("Transaction history (newest first)", _transactionsGrid), 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildBetTab()
    {
        var page = CreateTabPage("BET Simulator");

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var request = CreateAutoSizeTable(columns: 4, rows: 5);
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _betCurrency = CreateCurrencyCombo();
        _betAmount = CreateAmountInput();
        _betConcurrency = CreateConcurrencyInput(10);
        _betReferencePrefix = CreateTextBox("Prefix for generated references");
        _betReferencePrefix.Text = "bet";

        request.Controls.Add(CreateLabel("Currency"), 0, 0);
        request.Controls.Add(CreateLabel("Amount"), 1, 0);
        request.Controls.Add(CreateLabel("Concurrent requests"), 2, 0);
        request.Controls.Add(CreateLabel("Reference prefix"), 3, 0);
        request.Controls.Add(_betCurrency, 0, 1);
        request.Controls.Add(_betAmount, 1, 1);
        request.Controls.Add(_betConcurrency, 2, 1);
        request.Controls.Add(_betReferencePrefix, 3, 1);

        _betUniqueReference = new RadioButton
        {
            Text = "Unique referenceId per request (independent bets)",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(3, 8, 24, 3)
        };
        _betReuseReference = new RadioButton
        {
            Text = "Reuse one referenceId for every request (duplicate-request test)",
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3)
        };
        var referenceMode = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            WrapContents = true,
            Margin = new Padding(0)
        };
        referenceMode.Controls.Add(_betUniqueReference);
        referenceMode.Controls.Add(_betReuseReference);
        request.Controls.Add(referenceMode, 0, 2);
        request.SetColumnSpan(referenceMode, 4);

        _betSharedReference = CreateTextBox("Reference id reused by every request");
        _betGenerateReferenceButton = CreateButton("Generate", null);
        request.Controls.Add(_betSharedReference, 0, 3);
        request.SetColumnSpan(_betSharedReference, 3);
        request.Controls.Add(_betGenerateReferenceButton, 3, 3);

        _betRoleHintLabel = CreateHint(string.Empty);
        request.Controls.Add(_betRoleHintLabel, 0, 4);
        request.SetColumnSpan(_betRoleHintLabel, 4);

        _startBetButton = CreateButton("Start BET simulation", null);
        _betCancelButton = CreateButton("Cancel", null);
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 2)
        };
        actions.Controls.Add(_startBetButton);
        actions.Controls.Add(_betCancelButton);

        var counters = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            WrapContents = true,
            Margin = new Padding(0)
        };
        _betTotalLabel = CreateCounter("Total: 0");
        _betSuccessLabel = CreateCounter("Succeeded: 0");
        _betRejectedLabel = CreateCounter("Rejected: 0");
        _betCancelledLabel = CreateCounter("Cancelled/error: 0");
        _betElapsedLabel = CreateCounter("Total execution: 0 ms");
        counters.Controls.Add(_betTotalLabel);
        counters.Controls.Add(_betSuccessLabel);
        counters.Controls.Add(_betRejectedLabel);
        counters.Controls.Add(_betCancelledLabel);
        counters.Controls.Add(_betElapsedLabel);

        var betHint = CreateHint(
            "Unique mode creates independent bets; exactly the requests covered by the balance should succeed. " +
            "Reuse mode sends the same referenceId N times: one request should be accepted (201) and the others " +
            "rejected with 409 bet_reference_exists. Set the amount above the balance to test insufficient funds.");

        _betResultsGrid = CreateResultsGrid();

        layout.Controls.Add(CreateGroup("Request", request), 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(CreateGroup("This run", counters), 0, 2);
        layout.Controls.Add(betHint, 0, 3);
        layout.Controls.Add(CreateFilledGroup("Request results", _betResultsGrid), 0, 4);

        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildWinTab()
    {
        var page = CreateTabPage("WIN Simulator");

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var request = CreateAutoSizeTable(columns: 4, rows: 5);
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        request.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _winCurrency = CreateCurrencyCombo();
        _winReference = CreateTextBox("referenceId of an existing BET");
        _winAmount = CreateAmountInput();
        _winConcurrency = CreateConcurrencyInput(5);

        request.Controls.Add(CreateLabel("Currency"), 0, 0);
        request.Controls.Add(CreateLabel("BET referenceId"), 1, 0);
        request.Controls.Add(CreateLabel("WIN amount"), 2, 0);
        request.Controls.Add(CreateLabel("Concurrent requests"), 3, 0);
        request.Controls.Add(_winCurrency, 0, 1);
        request.Controls.Add(_winReference, 1, 1);
        request.Controls.Add(_winAmount, 2, 1);
        request.Controls.Add(_winConcurrency, 3, 1);

        _winTargetLabel = CreateHint("Target player: (none selected)");
        request.Controls.Add(_winTargetLabel, 0, 2);
        request.SetColumnSpan(_winTargetLabel, 4);

        _winRoleHintLabel = CreateHint(string.Empty);
        request.Controls.Add(_winRoleHintLabel, 0, 3);
        request.SetColumnSpan(_winRoleHintLabel, 4);

        var winHint = CreateHint(
            "Every request settles the exact BET reference above for the target player and currency. " +
            "The ledger allows one payout, so a concurrent run should produce one 201 and 409 bet_already_settled " +
            "for the rest.");
        request.Controls.Add(winHint, 0, 4);
        request.SetColumnSpan(winHint, 4);

        _startWinButton = CreateButton("Start WIN simulation", null);
        _winCancelButton = CreateButton("Cancel", null);
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 2)
        };
        actions.Controls.Add(_startWinButton);
        actions.Controls.Add(_winCancelButton);

        var counters = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            WrapContents = true,
            Margin = new Padding(0)
        };
        _winTotalLabel = CreateCounter("Total: 0");
        _winSuccessLabel = CreateCounter("Succeeded: 0");
        _winRejectedLabel = CreateCounter("Rejected: 0");
        _winCancelledLabel = CreateCounter("Cancelled/error: 0");
        _winElapsedLabel = CreateCounter("Total execution: 0 ms");
        counters.Controls.Add(_winTotalLabel);
        counters.Controls.Add(_winSuccessLabel);
        counters.Controls.Add(_winRejectedLabel);
        counters.Controls.Add(_winCancelledLabel);
        counters.Controls.Add(_winElapsedLabel);

        _winResultsGrid = CreateResultsGrid();

        layout.Controls.Add(CreateGroup("Settlement", request), 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(CreateGroup("This run", counters), 0, 2);
        layout.Controls.Add(CreateFilledGroup("Request results", _winResultsGrid), 0, 3);

        page.Controls.Add(layout);
        return page;
    }

    private void BuildResultsTab(TabPage page)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lastRunLabel = CreateHint("No simulation has been run yet.");
        _lastRunLabel.Height = 46;
        layout.Controls.Add(CreateGroup("Last run", _lastRunLabel), 0, 0);

        layout.Controls.Add(BuildVerificationGroup(), 0, 1);

        _resultsGrid = CreateResultsGrid();
        layout.Controls.Add(CreateFilledGroup("Request results (successful and failed)", _resultsGrid), 0, 2);

        page.Controls.Add(layout);
    }

    private GroupBox BuildVerificationGroup()
    {
        var table = CreateAutoSizeTable(columns: 7, rows: 4);
        for (var column = 0; column < 7; column++)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7));
        }

        var headers = new[] { "Currency", "Starting balance", "Ledger delta", "Expected balance", "Actual balance", "Difference", "Verification" };
        for (var column = 0; column < headers.Length; column++)
        {
            table.Controls.Add(CreateColumnHeader(headers[column]), column, 0);
        }

        _verificationCurrencyLabel = CreateVerificationLabel("—");
        _verificationStartLabel = CreateVerificationLabel("—");
        _verificationDeltaLabel = CreateVerificationLabel("—");
        _verificationExpectedLabel = CreateVerificationLabel("—");
        _verificationActualLabel = CreateVerificationLabel("—");
        _verificationDifferenceLabel = CreateVerificationLabel("—");
        _verificationStatusLabel = CreateVerificationLabel("Not run");

        table.Controls.Add(_verificationCurrencyLabel, 0, 1);
        table.Controls.Add(_verificationStartLabel, 1, 1);
        table.Controls.Add(_verificationDeltaLabel, 2, 1);
        table.Controls.Add(_verificationExpectedLabel, 3, 1);
        table.Controls.Add(_verificationActualLabel, 4, 1);
        table.Controls.Add(_verificationDifferenceLabel, 5, 1);
        table.Controls.Add(_verificationStatusLabel, 6, 1);

        _refreshBalanceButton = CreateButton("Refresh balance", null);
        _refreshHistoryButton = CreateButton("Refresh transactions", null);
        _clearResultsButton = CreateButton("Clear results", null);
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            WrapContents = false,
            Margin = new Padding(0, 8, 0, 0)
        };
        actions.Controls.Add(_refreshBalanceButton);
        actions.Controls.Add(_refreshHistoryButton);
        actions.Controls.Add(_clearResultsButton);
        table.Controls.Add(actions, 0, 2);
        table.SetColumnSpan(actions, 7);

        var note = CreateHint(
            "Expected = starting balance captured when the run started + the signed ledger amounts the API reported " +
            "for accepted requests. Actual is read back from the wallet after the run.");
        table.Controls.Add(note, 0, 3);
        table.SetColumnSpan(note, 7);

        return CreateGroup("Balance verification", table);
    }

    private StatusStrip BuildStatusStrip()
    {
        _statusLabel = new ToolStripStatusLabel
        {
            Text = "Not authenticated. Paste a Keycloak access token to begin.",
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var strip = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false };
        strip.Items.Add(_statusLabel);
        return strip;
    }

    private DataGridView CreateResultsGrid()
    {
        var grid = CreateGrid();
        AddColumn(grid, "#", nameof(SimulationResult.Index), width: 44, alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(grid, "Operation", nameof(SimulationResult.Operation), width: 74);
        AddColumn(grid, "Currency", nameof(SimulationResult.Currency), width: 74);
        AddColumn(grid, "Amount", nameof(SimulationResult.Amount), width: 100, format: "0.########",
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(grid, "Reference", nameof(SimulationResult.ReferenceId), width: 220);
        AddColumn(grid, "HTTP", nameof(SimulationResult.HttpStatus), width: 56, alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn(grid, "Result", nameof(SimulationResult.Status), width: 96);
        AddColumn(grid, "Error code", nameof(SimulationResult.Code), width: 160);
        AddColumn(grid, "Message", nameof(SimulationResult.Message), fillWeight: 100);
        AddColumn(grid, "Elapsed (ms)", nameof(SimulationResult.ElapsedMilliseconds), width: 96,
            alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn(grid, "Balance after", nameof(SimulationResult.BalanceAfterText), width: 120,
            alignment: DataGridViewContentAlignment.MiddleRight);

        grid.CellFormatting += ResultsGridOnCellFormatting;
        grid.DataSource = _results;
        return grid;
    }

    private void ResultsGridOnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        if (grid.Rows[e.RowIndex].DataBoundItem is not SimulationResult result || e.CellStyle is null)
        {
            return;
        }

        e.CellStyle.BackColor = result.Outcome switch
        {
            ApiOutcome.Success => Color.FromArgb(232, 246, 233),
            ApiOutcome.HttpError => Color.FromArgb(253, 235, 235),
            _ => Color.FromArgb(240, 240, 240)
        };

        if (grid.Columns[e.ColumnIndex].DataPropertyName == nameof(SimulationResult.Status))
        {
            e.CellStyle.Font = _outcomeFont;
            e.CellStyle.ForeColor = result.Outcome == ApiOutcome.Success ? Color.DarkGreen : Color.Firebrick;
        }
    }

    private static DataGridView CreateGrid() => new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        AutoGenerateColumns = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
        BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.None,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        EditMode = DataGridViewEditMode.EditProgrammatically,
        MultiSelect = false,
        ReadOnly = true,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect
    };

    private static void AddColumn(
        DataGridView grid,
        string header,
        string propertyName,
        int width = 100,
        string? format = null,
        DataGridViewContentAlignment alignment = DataGridViewContentAlignment.MiddleLeft,
        float fillWeight = 0)
    {
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            DataPropertyName = propertyName,
            Name = propertyName,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            Width = width,
            AutoSizeMode = fillWeight > 0
                ? DataGridViewAutoSizeColumnMode.Fill
                : DataGridViewAutoSizeColumnMode.None
        };

        if (fillWeight > 0)
        {
            column.FillWeight = fillWeight;
        }

        if (format is not null)
        {
            column.DefaultCellStyle.Format = format;
        }

        column.DefaultCellStyle.Alignment = alignment;
        grid.Columns.Add(column);
    }

    private static TabPage CreateTabPage(string title) =>
        new(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };

    private static TableLayoutPanel CreateAutoSizeTable(int columns, int rows)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = columns,
            RowCount = rows,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        for (var row = 0; row < rows; row++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        return table;
    }

    private static TableLayoutPanel CreateFillTable(int columns, int rows)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = columns,
            RowCount = rows,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        for (var row = 0; row < rows; row++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        return table;
    }

    private static GroupBox CreateGroup(string title, Control content)
    {
        content.Dock = DockStyle.Top;
        var group = new GroupBox
        {
            Text = title,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            Padding = new Padding(8, 6, 8, 8),
            Margin = new Padding(0, 0, 0, 6)
        };
        group.Controls.Add(content);
        return group;
    }

    private static GroupBox CreateFilledGroup(string title, Control content)
    {
        content.Dock = DockStyle.Fill;
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 8),
            Margin = new Padding(0, 0, 0, 6)
        };
        group.Controls.Add(content);
        return group;
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 8, 3, 3)
    };

    /// <summary>A wrapped, grey note; fixed height keeps table rows stable while it wraps.</summary>
    private static Label CreateHint(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Height = 34,
        Dock = DockStyle.Fill,
        ForeColor = SystemColors.GrayText,
        TextAlign = ContentAlignment.TopLeft,
        Margin = new Padding(3, 6, 3, 3)
    };

    private static Label CreateColumnHeader(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(3, 6, 12, 2)
    };

    private Label CreateVerificationLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = _valueFont,
        Margin = new Padding(3, 2, 12, 2)
    };

    private static Label CreateCounter(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(3, 4, 28, 4)
    };

    private static TextBox CreateTextBox(string placeholder) => new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = placeholder,
        Margin = new Padding(3, 3, 3, 3)
    };

    private static Button CreateButton(string text, EventHandler? onClick)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(3, 3, 3, 3),
            Padding = new Padding(8, 2, 8, 2)
        };

        if (onClick is not null)
        {
            button.Click += onClick;
        }

        return button;
    }

    private static ComboBox CreateCurrencyCombo()
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 100,
            Margin = new Padding(3, 3, 16, 3)
        };
        combo.Items.AddRange(SupportedCurrencies);
        combo.SelectedIndex = 0;
        return combo;
    }

    private static NumericUpDown CreateAmountInput() => new()
    {
        DecimalPlaces = 8,
        Minimum = 0.00000001m,
        Maximum = 1000000000m,
        Value = 1m,
        Increment = 1m,
        ThousandsSeparator = false,
        Width = 140,
        Margin = new Padding(3, 3, 16, 3)
    };

    private static NumericUpDown CreateConcurrencyInput(int value) => new()
    {
        Minimum = 1,
        Maximum = MaxConcurrency,
        Value = value,
        Increment = 1,
        Width = 80,
        Margin = new Padding(3, 3, 3, 3)
    };
}
