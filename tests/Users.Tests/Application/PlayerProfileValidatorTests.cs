using Users.Application.Players;

namespace Users.Tests.Application;

public sealed class PlayerProfileValidatorTests
{
    private readonly CreatePlayerProfileRequestValidator createValidator = new();
    private readonly UpdatePlayerProfileRequestValidator updateValidator = new();

    [Theory]
    [InlineData("", "jane@example.com")]
    [InlineData("   ", "jane@example.com")]
    [InlineData("Jane", "")]
    [InlineData("Jane", "not-an-email")]
    public void CreateRequest_WithInvalidValues_Fails(string displayName, string email)
    {
        var result = createValidator.Validate(new CreatePlayerProfileRequest(displayName, email));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void CreateRequest_WithValidValues_Passes()
    {
        var result = createValidator.Validate(new CreatePlayerProfileRequest("Jane Doe", "jane@example.com"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void UpdateRequest_WithTooLongDisplayName_Fails()
    {
        var result = updateValidator.Validate(new UpdatePlayerProfileRequest(new string('a', 101), "jane@example.com"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdatePlayerProfileRequest.DisplayName));
    }

    [Fact]
    public void UpdateRequest_WithValidValues_Passes()
    {
        var result = updateValidator.Validate(new UpdatePlayerProfileRequest("Jane Doe", "jane@example.com"));

        Assert.True(result.IsValid);
    }
}
