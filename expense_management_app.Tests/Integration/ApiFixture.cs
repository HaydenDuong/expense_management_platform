using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using expense_management_app.Contracts.Auth;
using expense_management_app.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Receipt and expense API";
}

public class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16").Build();
    private readonly DirectoryInfo _uploadDirectory = Directory.CreateTempSubdirectory("expense-tests-");
    private WebApplicationFactory<Program> _factory = null!;

    public string UploadRoot => _uploadDirectory.FullName;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();

        // WebApplicationFactory starts the real app in an in-process test server.
        // https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:Postgres", _database.GetConnectionString());
            builder.UseSetting("Storage:Local:RootPath", UploadRoot);
            builder.UseSetting("Jwt:Issuer", "ExpenseTestApi");
            builder.UseSetting("Jwt:Audience", "ExpenseTestClient");
            builder.UseSetting("Jwt:Secret", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
            builder.UseSetting("Jwt:AccessTokenMinutes", "15");
            builder.UseSetting("Jwt:RefreshTokenDays", "30");
        });

        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Check the connection before applying any migration.
        Assert.Equal(_database.GetConnectionString(), db.Database.GetConnectionString());
        await db.Database.MigrateAsync();
    }

    public HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    public AsyncServiceScope CreateScope() => _factory.Services.CreateAsyncScope();

    public static async Task<AuthResponse> RegisterAndLoginAsync(HttpClient client)
    {
        var credentials = new RegisterRequest
        {
            Email = $"receipt-test-{Guid.NewGuid():N}@example.com",
            Password = "Local-test-password-123!"
        };

        using var registration = await client.PostAsJsonAsync("/auth/register", credentials);
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var login = await client.PostAsJsonAsync("/auth/login", credentials);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = Assert.IsType<AuthResponse>(await login.Content.ReadFromJsonAsync<AuthResponse>());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return tokens;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_factory is not null)
                await _factory.DisposeAsync();
        }
        finally
        {
            try
            {
                await _database.DisposeAsync();
            }
            finally
            {
                // This directory was created uniquely for this fixture.
                _uploadDirectory.Delete(recursive: true);
            }
        }
    }
}
