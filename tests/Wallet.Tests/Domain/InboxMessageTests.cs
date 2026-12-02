using Wallet.Domain.Common;
using Wallet.Domain.Inbox;

namespace Wallet.Tests.Domain;

public sealed class InboxMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Record_StoresValues()
    {
        var message = InboxMessage.Record(" 2eca64af-278c-4bdb-a9ae-f675830a95b5 ", "PlayerRegistered", Now);

        Assert.Equal("2eca64af-278c-4bdb-a9ae-f675830a95b5", message.MessageId);
        Assert.Equal("PlayerRegistered", message.EventType);
        Assert.Equal(Now, message.ProcessedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Record_WithoutMessageId_Throws(string? messageId) =>
        Assert.Throws<DomainException>(() => InboxMessage.Record(messageId, "PlayerRegistered", Now));

    [Fact]
    public void Record_WithTooLongMessageId_Throws() =>
        Assert.Throws<DomainException>(() =>
            InboxMessage.Record(new string('m', InboxMessage.MessageIdMaxLength + 1), "PlayerRegistered", Now));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Record_WithoutEventType_Throws(string? eventType) =>
        Assert.Throws<DomainException>(() => InboxMessage.Record("message-1", eventType, Now));

    [Fact]
    public void Record_WithTooLongEventType_Throws() =>
        Assert.Throws<DomainException>(() =>
            InboxMessage.Record("message-1", new string('e', InboxMessage.EventTypeMaxLength + 1), Now));
}
