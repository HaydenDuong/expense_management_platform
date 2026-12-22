using System.Net;
using System.Net.Http.Json;
using expense_management_app.Contracts.Expenses.Requests;
using expense_management_app.Contracts.Expenses.Responses;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class ExpenseTests(ApiFixture api)
{
    [Fact]
    public async Task GetExpense_ReturnsItToTheOwnerAndHidesItFromAnotherUser()
    {
        // Arrange: each client has its own user's bearer token.
        using var owner = api.CreateClient();
        using var otherUser = api.CreateClient();
        await ApiFixture.RegisterAndLoginAsync(owner);
        await ApiFixture.RegisterAndLoginAsync(otherUser);
        var request = new CreateExpenseRequest
        {
            Merchant = "Test Grocery Store",
            Amount = 12.50m,
            Currency = "AUD",
            ExpenseDate = new DateTime(2025, 1, 15, 0, 0, 0, DateTimeKind.Utc)
        };
        using var created = await owner.PostAsJsonAsync("/expenses", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var expense = Assert.IsType<ExpenseResponse>(await created.Content.ReadFromJsonAsync<ExpenseResponse>());
        var path = $"/expenses/{expense.Id}";

        // Act
        using var ownerResponse = await owner.GetAsync(path);
        using var otherResponse = await otherUser.GetAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        var found = Assert.IsType<ExpenseResponse>(await ownerResponse.Content.ReadFromJsonAsync<ExpenseResponse>());
        Assert.Equal(expense.Id, found.Id);
        Assert.Equal(request.Amount, found.Amount);
        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
    }
}
