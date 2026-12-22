using expense_management_app.Services.Authentication;
using Xunit;

namespace ExpenseManagement.Tests.Unit;

public class RefreshTokenServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void HashRefreshToken_ReturnsKnownSha256DigestAsBase64()
    {
        // Arrange: use a fixed input and a precomputed expected value.
        var service = new RefreshTokenService();
        const string token = "abc";
        const string expected = "ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=";

        // Act
        var actual = service.HashRefreshToken(token);

        // Assert
        Assert.Equal(expected, actual);
    }
}
