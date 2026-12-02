using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallet.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Data-only migration: the ledger stores signed amounts, so BET rows recorded before this
    /// change must become negative. WIN rows are already credits and are left untouched, as are
    /// the BalanceBefore/BalanceAfter audit values and every reference id.
    /// </summary>
    public partial class SignedTransactionAmounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE dbo.WalletTransactions
                SET Amount = -Amount
                WHERE [Type] = N'BET' AND Amount > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE dbo.WalletTransactions
                SET Amount = -Amount
                WHERE [Type] = N'BET' AND Amount < 0;
                """);
        }
    }
}
