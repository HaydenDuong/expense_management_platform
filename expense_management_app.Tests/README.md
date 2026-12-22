# Milestones 1–4 reference tests

Run these commands from the repository root with the .NET 10 SDK.

```powershell
# Unit tests only. Docker is optional for this command.
dotnet test .\expense_management_app.Tests\expense_management_app.Tests.csproj --filter "Category=Unit"

# Full suite. Start Docker Desktop with Linux containers first.
dotnet test .\expense_management_app.Tests\expense_management_app.Tests.csproj
```

The integration fixture starts a disposable PostgreSQL 16 container, applies the app's EF Core migrations, and directs receipt uploads to a temporary directory. Testcontainers may download images on the first run. The tests share the fixture and create fresh users for their scenarios. The fixture disposes the test host and database container and removes its temporary upload directory at the end of the run.

## Read these two tests first

- **Unit/RefreshTokenServiceTests.cs** uses a fixed input and expected output. Arrange creates a service and defines the expected digest. Act calls the service. Assert compares the result with the known value. `[Fact]` tells xUnit this method is a test.
- **Integration/ReceiptTests.cs** uses the same structure with real dependencies. Arrange logs in a new user and creates a multipart request. Act sends the request to the app. Assert checks the HTTP result, then queries PostgreSQL and reads the saved file. A `201 Created` response would pass the first assertion even if the stored bytes were wrong.

For your first Milestone 5 test, call `LocalObjectStorage` directly with a fresh temporary directory. Arrange an existing file and a stream with different bytes. Attempt to upload to the same key, then assert the expected failure and compare the file's bytes with the original content. This test can run without HTTP, PostgreSQL, or Docker.

References: [xUnit test fundamentals](https://xunit.net/docs/getting-started/v2/getting-started), [ASP.NET Core integration tests](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0), and [Testcontainers PostgreSQL](https://dotnet.testcontainers.org/modules/postgres/).
