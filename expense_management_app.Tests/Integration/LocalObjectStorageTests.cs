using expense_management_app.Infrastructure.Storage;
using expense_management_app.Options.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

public class LocalObjectStorageTests
{
  private sealed class TestWebHostEnvironment : IWebHostEnvironment
  {
      public string ApplicationName { get; set; } = "Tests";
      public string EnvironmentName { get; set; } = "Testing";
      public string ContentRootPath { get; set; } = string.Empty;
      public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
      public string WebRootPath { get; set; } = string.Empty;
      public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_WhenKeyAlreadyExists_PreservesOriginalBytes()
  {
    // Create a new folder inside the operating system's temporary folder
    // Directory = class that provide `.CreateTempSubdirectory` method
    // tempDirectory = a `DirectoryInfo` object representing that "expense-storage-test` folder created inside OS's temporary folder
    var tempDirectory = Directory.CreateTempSubdirectory("expense-storage-test");

      try
      {
        // Arrange: put an original file on disk
        const string storageKey = "receipt.pdf";
        byte[] originalBytes = [1, 2, 3];
        var fullPath = Path.Combine(tempDirectory.FullName, storageKey);
        await File.WriteAllBytesAsync(fullPath, originalBytes);

        // Constructor
        // Construct the storageProvider
        // So throught this object: we can either using:
        // UploadAsync, DownloadAsync, DeleteAsync upon the file written at fullPath
        var storage = new LocalObjectStorage(

          // Storage Settings
          // `new LocalStorageOptions{...}`: creates the setting object and sets its property
          // Options.Create(...) wraps it in the IOption<LocalStorageOptions> type that the constructor expects
          // The provider reads the path through `options.Value.RootPath`
          Options.Create(new LocalStorageOptions
          {
            RootPath = tempDirectory.FullName
          }),

          // Environment Information
          // `new TestWebHostEnvironment()`: creates the small helper which the provider would use its `ContentRootPath` for a relative storage root.
          new TestWebHostEnvironment(),

          // A Logger
          // This supplies a logger that discards messages as this test observes the exception and the file on disk
          NullLogger<LocalObjectStorage>.Instance
        );

        // Prepare the bytes for the second upload
        // Puts 3 new bytes in memory
        byte[] replacementBytes = [4, 5, 6];

        // Wraps those 3 bytes in a stream because `UploadAsync` expects a `Stream`
        using var replacement = new MemoryStream(replacementBytes);

        // Act and assert: uploading to the existing key should fail
        await Assert.ThrowsAsync<IOException>(() =>
        storage.UploadAsync(storageKey, replacement, "application/pdf"));

        // Assert
        // Read the file back and compare its contents
        // Because this test is to make sure the original file is not overwrite
        // The purpose of this test: prove that uploading to an existing storageKey is rejected and leaves the original file intact
        var bytesAfterUpload = await File.ReadAllBytesAsync(fullPath);
        Assert.Equal(originalBytes, bytesAfterUpload);
      }
      finally
      {
        tempDirectory.Delete(recursive: true);
      }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_WhenKeyIsNew_WritesExpectedBytes()
  {
      var tempDirectory = Directory.CreateTempSubdirectory("expense-storage-test");

      try
      {
        // Arrange: prepare a file to write to the empty folder
        const string storageKey = "receipt.pdf";
        byte[] fileBytes = [4, 5, 6];
        var fullPath = Path.Combine(tempDirectory.FullName, storageKey);

        // Construct the storageProvider
        var storage = new LocalObjectStorage(
          Options.Create(new LocalStorageOptions
          {
            RootPath = tempDirectory.FullName
          }),

          new TestWebHostEnvironment(),

          NullLogger<LocalObjectStorage>.Instance
        );

        // Wrap the file in a stream for uploading
        using var fileStream = new MemoryStream(fileBytes);

        // Act
        await storage.UploadAsync(storageKey, fileStream, "application/pdf");

        // Assert
        var bytesAfterUpload = await File.ReadAllBytesAsync(fullPath);

        Assert.Equal(fileBytes, bytesAfterUpload);

    }
    finally
    {
      tempDirectory.Delete(recursive: true);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DownloadAsync_WhenTheFileExists()
  {
    var tempDirectory = Directory.CreateTempSubdirectory("expense-storage-test");

    try
    {
      // Arrange: writes a file into the disk
      const string storageKey = "receipt.pdf";
      byte[] fileBytes = [1, 2, 3];
      var fullPath = Path.Combine(tempDirectory.FullName, storageKey);
      await File.WriteAllBytesAsync(fullPath, fileBytes);

      // Construct the storageProvider
      var storage = new LocalObjectStorage(
        Options.Create(new LocalStorageOptions
        {
          RootPath = tempDirectory.FullName
        }),

        new TestWebHostEnvironment(),

        NullLogger<LocalObjectStorage>.Instance
      );

      // Act
      await using var downloadedStream = await storage.DownloadAsync(storageKey);
      
      // The `MemoryStream` buffer gives a place to collect the downloaded bytes in memory
      // so we can compare later on.
      using var buffer = new MemoryStream();

      // Reads from the downloaded stream and writes into the memory buffer
      // Syntax: sourec.CopyToAsync(destination)
      await downloadedStream.CopyToAsync(buffer);
      
      // Assert
      // `buffer.ToArray()` gives a byte[]
      byte[] downloadedBytes = buffer.ToArray();
      Assert.Equal(fileBytes, downloadedBytes);
    }
    finally
    {
      tempDirectory.Delete(recursive: true);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DeleteAsync_WhenFileExists_RemovesFile()
  {
    var tempDirectory = Directory.CreateTempSubdirectory("expense-storage-test");

    try
    {
      // Arrange: writes a file into the disk
      const string storageKey = "receipt.pdf";
      byte[] fileBytes = [1, 2, 3];
      var fullPath = Path.Combine(tempDirectory.FullName, storageKey);
      await File.WriteAllBytesAsync(fullPath, fileBytes);

      // Construct the storageProvider
      var storage = new LocalObjectStorage(
        Options.Create(new LocalStorageOptions
        {
          RootPath = tempDirectory.FullName
        }),

        new TestWebHostEnvironment(),

        NullLogger<LocalObjectStorage>.Instance
      );

      // Act
      await storage.DeleteAsync(storageKey);

      // Assert
      Assert.False(File.Exists(fullPath));
    }
    finally
    {
      tempDirectory.Delete(recursive: true);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DeleteAsync_WhenFileIsMissing_CompleteSuccessfully()
  {
    var tempDirectory = Directory.CreateTempSubdirectory("expense-storage-test");

    try
    {
      // Arrange
      const string storageKey = "receipt.pdf";
      var fullPath = Path.Combine(tempDirectory.FullName, storageKey);

      // Construct storageProvider
      var storage = new LocalObjectStorage(
        Options.Create(new LocalStorageOptions
        {
          RootPath = tempDirectory.FullName
        }),

        new TestWebHostEnvironment(),

        NullLogger<LocalObjectStorage>.Instance
      );

      // Act
      await storage.DeleteAsync(storageKey);

      // Assert
      Assert.False(File.Exists(fullPath)); 
    }
    finally
    {
      tempDirectory.Delete(recursive: true);
    }
  }
}
