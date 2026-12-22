using System.Net;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class FoundationTests(ApiFixture api)
{
    [Fact]
    public async Task Health_ReturnsHealthy_WhenPostgresIsAvailable()
    {
        // Arrange
        using var client = api.CreateClient();

        // Act
        using var response = await client.GetAsync("/health");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
