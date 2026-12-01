using Users.Domain.Common;
using Users.Domain.Players;

namespace Users.Tests.Domain;

public sealed class PlayerTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_NormalizesInputAndSetsTimestamps()
    {
        var player = Player.Create(" subject-1 ", "  Jane Doe ", "  Jane@Example.COM ", Now);

        Assert.NotEqual(Guid.Empty, player.Id);
        Assert.Equal("subject-1", player.SubjectId);
        Assert.Equal("Jane Doe", player.DisplayName);
        Assert.Equal("jane@example.com", player.Email);
        Assert.Equal(Now, player.CreatedAt);
        Assert.Equal(Now, player.UpdatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutSubject_Throws(string subjectId) =>
        Assert.Throws<DomainException>(() => Player.Create(subjectId, "Jane", "jane@example.com", Now));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutDisplayName_Throws(string displayName) =>
        Assert.Throws<DomainException>(() => Player.Create("subject-1", displayName, "jane@example.com", Now));

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public void Create_WithInvalidEmail_Throws(string email) =>
        Assert.Throws<DomainException>(() => Player.Create("subject-1", "Jane", email, Now));

    [Fact]
    public void Create_WithTooLongDisplayName_Throws() =>
        Assert.Throws<DomainException>(() =>
            Player.Create("subject-1", new string('a', Player.DisplayNameMaxLength + 1), "jane@example.com", Now));

    [Fact]
    public void UpdateProfile_ChangesValuesAndUpdatedAt()
    {
        var player = Player.Create("subject-1", "Jane", "jane@example.com", Now);
        var later = Now.AddHours(1);

        player.UpdateProfile("Jane Smith", "JANE.SMITH@example.com", later);

        Assert.Equal("Jane Smith", player.DisplayName);
        Assert.Equal("jane.smith@example.com", player.Email);
        Assert.Equal(Now, player.CreatedAt);
        Assert.Equal(later, player.UpdatedAt);
    }

    [Fact]
    public void UpdateProfile_WithInvalidValues_ThrowsAndKeepsState()
    {
        var player = Player.Create("subject-1", "Jane", "jane@example.com", Now);

        Assert.Throws<DomainException>(() => player.UpdateProfile(" ", "other@example.com", Now.AddHours(1)));

        Assert.Equal("Jane", player.DisplayName);
        Assert.Equal(Now, player.UpdatedAt);
    }
}
