using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Wallet.Domain.Common;
using Wallet.Domain.Inbox;
using Wallet.Domain.Wallets;
using Wallet.Infrastructure.Persistence;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Persistence;

/// <summary>
/// Verifies the EF Core model (indexes, keys, precision) without touching a database.
/// </summary>
public sealed class WalletModelTests
{
    private static readonly IModel Model = BuildModel();

    [Fact]
    public void Wallets_HaveUniquePlayerAndCurrencyIndex()
    {
        var wallets = Entity<WalletAggregate>();

        Assert.True(HasUniqueIndex(wallets, nameof(WalletAggregate.PlayerId), nameof(WalletAggregate.Currency)));
    }

    [Fact]
    public void Wallets_StoreSubjectIdWithUniqueSubjectAndCurrencyIndex()
    {
        var wallets = Entity<WalletAggregate>();
        var subjectId = wallets.FindProperty(nameof(WalletAggregate.SubjectId))!;

        Assert.Equal(WalletAggregate.SubjectIdMaxLength, subjectId.GetMaxLength());
        Assert.False(subjectId.IsNullable);
        Assert.True(HasUniqueIndex(wallets, nameof(WalletAggregate.SubjectId), nameof(WalletAggregate.Currency)));
    }

    [Fact]
    public void Wallets_StoreBalanceWithFinancialPrecision()
    {
        var balance = Entity<WalletAggregate>().FindProperty(nameof(WalletAggregate.Balance))!;

        Assert.Equal(Money.Precision, balance.GetPrecision());
        Assert.Equal(Money.Scale, balance.GetScale());
        Assert.Equal(typeof(decimal), balance.ClrType);
    }

    [Fact]
    public void Wallets_StoreCurrencyCode()
    {
        var currency = Entity<WalletAggregate>().FindProperty(nameof(WalletAggregate.Currency))!;

        Assert.Equal(typeof(string), currency.GetValueConverter()!.ProviderClrType);
        Assert.Equal(Currency.CodeMaxLength, currency.GetMaxLength());
    }

    [Theory]
    [InlineData(nameof(WalletTransaction.Amount))]
    [InlineData(nameof(WalletTransaction.BalanceBefore))]
    [InlineData(nameof(WalletTransaction.BalanceAfter))]
    public void Transactions_StoreAmountsWithFinancialPrecision(string propertyName)
    {
        var property = Entity<WalletTransaction>().FindProperty(propertyName)!;

        Assert.Equal(Money.Precision, property.GetPrecision());
        Assert.Equal(Money.Scale, property.GetScale());
        Assert.Equal(typeof(decimal), property.ClrType);
    }

    [Fact]
    public void Transactions_HaveUniqueIdempotencyIndex()
    {
        var transactions = Entity<WalletTransaction>();

        Assert.True(HasUniqueIndex(
            transactions,
            nameof(WalletTransaction.WalletId),
            nameof(WalletTransaction.Type),
            nameof(WalletTransaction.ReferenceId)));
    }

    [Fact]
    public void Transactions_AreNotDeletedWithTheirWallet()
    {
        var foreignKey = Assert.Single(Entity<WalletTransaction>().GetForeignKeys());

        Assert.Equal(typeof(WalletAggregate), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
    }

    [Theory]
    [InlineData(nameof(WalletTransaction.WalletId), nameof(WalletTransaction.CreatedAt))]
    [InlineData(nameof(WalletTransaction.PlayerId), nameof(WalletTransaction.CreatedAt))]
    public void Transactions_HaveHistoryIndexes(string firstColumn, string secondColumn)
    {
        var transactions = Entity<WalletTransaction>();

        Assert.Contains(
            transactions.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual([firstColumn, secondColumn]));
    }

    [Fact]
    public void InboxMessages_UseMessageIdAsPrimaryKey()
    {
        var inbox = Entity<InboxMessage>();

        Assert.Equal([nameof(InboxMessage.MessageId)], inbox.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(InboxMessage.MessageIdMaxLength, inbox.FindProperty(nameof(InboxMessage.MessageId))!.GetMaxLength());
    }

    private static IEntityType Entity<TEntity>() =>
        Model.FindEntityType(typeof(TEntity))
        ?? throw new InvalidOperationException($"Entity {typeof(TEntity).Name} is not part of the Wallet model.");

    private static bool HasUniqueIndex(IEntityType entity, params string[] properties) =>
        entity.GetIndexes().Any(index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(properties));

    private static IModel BuildModel()
    {
        var options = new DbContextOptionsBuilder<WalletDbContext>()
            .UseSqlServer("Server=localhost;Database=wallet-model-inspection;Integrated Security=True;TrustServerCertificate=True")
            .Options;

        using var context = new WalletDbContext(options);
        return context.Model;
    }
}
