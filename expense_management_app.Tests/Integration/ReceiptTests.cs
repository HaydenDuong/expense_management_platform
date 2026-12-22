using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using expense_management_app.Contracts.Receipts.Responses;
using expense_management_app.Infrastructure.Persistence;
using expense_management_app.Models.Receipts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Org.BouncyCastle.Bcpg;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class ReceiptTests(ApiFixture api)
{
    // The current upload validator checks the PNG signature. These synthetic bytes
    // exercise that contract without requiring a real receipt.
    private static readonly byte[] ReceiptBytes = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3];

    private static MultipartFormDataContent CreateReceiptForm(string fileName)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(ReceiptBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "File", fileName);
        return form;
    }

    [Fact]
    public async Task Upload_PersistsMetadataAndOriginalBytes()
    {
        // Arrange
        using var client = api.CreateClient();
        var login = await ApiFixture.RegisterAndLoginAsync(client);
        using var form = CreateReceiptForm("test-receipt.png");

        // Act
        using var response = await client.PostAsync("/receipts", form);

        // Assert: check what the client sees and what the system actually stored.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var receipt = Assert.IsType<ReceiptResponse>(await response.Content.ReadFromJsonAsync<ReceiptResponse>());
        Assert.Equal("test-receipt.png", receipt.OriginalFileName);
        Assert.Equal(ReceiptStatus.Pending, receipt.Status);

        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Receipts.SingleAsync(r => r.Id == receipt.Id);
        Assert.Equal(login.User.Id, stored.AppUserId);
        Assert.Equal("test-receipt.png", stored.OriginalFileName);
        Assert.Equal("image/png", stored.ContentType);
        Assert.Equal((long)ReceiptBytes.Length, stored.FileSize);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(ReceiptBytes)).ToLowerInvariant(), stored.ContentHash);
        var path = Path.Combine(api.UploadRoot, stored.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(ReceiptBytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Upload_RejectsDuplicateContentForTheSameUser()
    {
        // Arrange: the names differ, but the bytes and user are the same.
        using var client = api.CreateClient();
        var login = await ApiFixture.RegisterAndLoginAsync(client);
        using var original = CreateReceiptForm("original.png");
        using var created = await client.PostAsync("/receipts", original);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var duplicate = CreateReceiptForm("renamed.png");

        // Act
        using var response = await client.PostAsync("/receipts", duplicate);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var receipts = await db.Receipts.Where(r => r.AppUserId == login.User.Id).ToListAsync();
        Assert.Equal("original.png", Assert.Single(receipts).OriginalFileName);
    }

    [Fact]
    public async Task Delete_WhenPendingReceiptIsOwnedByUser_RemovesMetadataAndFile()
    {
        // Arrange: upload a receipt as the user who will delete it
        // api.CreateClient() returns an HttpClient connected to the test instance of this app
        using var client = api.CreateClient();

        // RegisterAndLoginAsync(client) - registers a user, logs them in, and sets the bearer token on that client's default request headers.
        // This is how the POST and DELETE later in the test both run as the same user.
        await ApiFixture.RegisterAndLoginAsync(client);

        using var form = CreateReceiptForm("test_receipt.png");

        // client.PostAsyn("/receipts", form) sends the form to the API
        // After `wait`, `created` contains the HTTP response
        using var created = await client.PostAsync("/receipts", form);

        // This checks the above setup succeeded with `201 Created`
        // If not, the test stops here.
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Read the receipt ID from the response
        // `created.Content` is the HTTP response body
        // `ReadFromJsonAsync<ReceiptResponse>()` reads the JSON and turns it into declared C# `ReceiptResponse` format (check ReceiptResponse.cs)
        // `Assert.IsType<ReceiptResponse>(...) - checks that the result is a `ReceiptResponse` and returns that typed object
        // If the body deserializes to null => this assertion fails
        var receipt = Assert.IsType<ReceiptResponse>(
            await created.Content.ReadFromJsonAsync<ReceiptResponse>()
        );

        // Find the db row and the physical file
        // `api.CreateScope()`: gives this test a dependency injection scope
        // From this scope, `GetRequiredService<AppDbContext>()` asks for the db context configured for the test database.
        // Again, `await using` arranges for C# to await disposal of the scope and its recouces when the test ends.
        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // `receipt` came from the HTTP response and gives the ID for the DELETE URL
        // `storedReceipt` came from the database and gives the storageKey for finding the file.
        var storedReceipt = await db.Receipts.SingleAsync(r => r.Id == receipt.Id);

        // `api.UploadRoot` is the temporary folder configured for this test run.
        // Check its structures in `ApiFixture.cs`
        var path = Path.Combine(
            api.UploadRoot,
            storedReceipt.StorageKey.Replace('/', Path.DirectorySeparatorChar)
        );

        // Use to confirm that this file is existing before deleting
        Assert.True(File.Exists(path));

        // Act: send DELETE as the same authenticated user
        using var deleted = await client.DeleteAsync($"/receipts/{receipt.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.False(await db.Receipts.AnyAsync(r => r.Id == receipt.Id));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Download_WhenRequestedByOwner_ReturnsOriginBytes()
    {
        // Arrange
        using var client = api.CreateClient();
        await ApiFixture.RegisterAndLoginAsync(client);

        using var form = CreateReceiptForm("test-receipt.png");
        using var created = await client.PostAsync("/receipts", form);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var receipt = Assert.IsType<ReceiptResponse>(
            await created.Content.ReadFromJsonAsync<ReceiptResponse>()
        );

        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var storedReceipt = await db.Receipts.SingleAsync(r => r.Id == receipt.Id);

        var path = Path.Combine(
            api.UploadRoot,
            storedReceipt.StorageKey.Replace('/', Path.DirectorySeparatorChar)
        );

        Assert.True(File.Exists(path));

        // Act
        using var response = await client.GetAsync($"/receipts/{receipt.Id}/download");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // `?.` works like optional chaining in TS.
        // It reads `MediaType` if the `ContentType` header exists.
        // If the header is missing, the expression gives `null` and the assertion fails.
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);

        // `ReadAsBytesArrayAsync()` reads the HTTP response body, so this test checks the bytes the client actually received.
        var downloadedBytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(ReceiptBytes, downloadedBytes);
    }

    [Fact]
    public async Task Download_WhenRequestedByAnotherUser_ReturnsNotFound()
    {
        // Arrange
        // Create an ownerClient, who made the upload to DB
        using var ownerClient = api.CreateClient();
        await ApiFixture.RegisterAndLoginAsync(ownerClient);

        using var form = CreateReceiptForm("test-receipt.png");
        using var created = await ownerClient.PostAsync("/receipts", form);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var receipt = Assert.IsType<ReceiptResponse>(
            await created.Content.ReadFromJsonAsync<ReceiptResponse>()
        );

        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var storedReceipt = await db.Receipts.SingleAsync(r => r.Id == receipt.Id);

        var path = Path.Combine(
            api.UploadRoot,
            storedReceipt.StorageKey.Replace('/', Path.DirectorySeparatorChar)
        );

        Assert.True(File.Exists(path));

        // Create an otherClient, who doesn't own the upload file of `ownerClient`
        using var otherClient = api.CreateClient();
        await ApiFixture.RegisterAndLoginAsync(otherClient);

        // Act
        using var response = await otherClient.GetAsync($"/receipts/{receipt.Id}/download");

        // Assert: otherClient requests for ownClient upload file will returns as NotFound
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
