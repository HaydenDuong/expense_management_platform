using System.Net;
using System.Net.Http.Json;
using expense_management_app.Contracts.Auth;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class AuthenticationTests(ApiFixture api)
{
    [Fact]
    public async Task Me_ReturnsTheAuthenticatedUser()
    {
        // Arrange
        using var client = api.CreateClient();
        var login = await ApiFixture.RegisterAndLoginAsync(client);

        // Act
        using var response = await client.GetAsync("/auth/me");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = Assert.IsType<AuthUserResponse>(await response.Content.ReadFromJsonAsync<AuthUserResponse>());
        Assert.Equal(login.User.Id, user.Id);
        Assert.Equal(login.User.Email, user.Email);
    }

    [Fact]
    public async Task Refresh_RejectsReuseOfARotatedToken()
    {
        // Arrange
        using var client = api.CreateClient();
        var login = await ApiFixture.RegisterAndLoginAsync(client);
        var request = new RefreshRequest { RefreshToken = login.RefreshToken };
        using var firstRefresh = await client.PostAsJsonAsync("/auth/refresh", request);
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);
        var rotated = Assert.IsType<AuthResponse>(await firstRefresh.Content.ReadFromJsonAsync<AuthResponse>());
        Assert.False(string.IsNullOrWhiteSpace(rotated.RefreshToken));
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);

        // Act
        using var replay = await client.PostAsJsonAsync("/auth/refresh", request);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }
}
