using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using expense_management_app.Infrastructure.Storage;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

public class MinioObjectStorageTests
{
  // Helper method for setting up a client
  private const string bucketName = "expense-management-app-receipts-storage";
  private static AmazonS3Client CreateClient()
  {
    var accessKey = Environment.GetEnvironmentVariable("MINIO_ROOT_USER")
      ?? throw new InvalidOperationException("Set MINIO_ROOT_USER before running this test.");
    
    var secretKey = Environment.GetEnvironmentVariable("MINIO_ROOT_PASSWORD")
      ?? throw new InvalidOperationException("Set MINIO_ROOT_PASSWORD before running this test.");

    var config = new AmazonS3Config
    {
      // Tells the client where to send requests
      // Port 9000 is your MinIO API port
      ServiceURL = "http://127.0.0.1:9000",

      // Puts the bucket name in URL path => "http:/127.0.0.1:9000/bucket-name/object-key"
      // The S3 "object key" is the storageKey passed to S3CompatibleObjectStorage.
      // where:
      // var request = new PutObjectRequest
      // {
      //    BucketName = _bucketName,
      //    Key = storageKey,
      //    ...
      // };
      ForcePathStyle = true,

      // Supplies the region value for signing the request
      // "ServiceURL" still determines the destination, so this client talks to the current local MinIO
      AuthenticationRegion = "us-east-1" 
    };

    // "new AmazonS3Client(accessKey, secretKey, config)" : passes 3 arguments to the SDK client's constructor
    // The client uses the credentials to sign requests
    // and the "config" to know where and how to send them
    return new AmazonS3Client(accessKey, secretKey, config);
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_WhenKeyIsNotExists()
  {
    // Arrange: Setting up both "client" and "bucketName"
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, bucketName);

    // Prepare a file for upload
    // $"..." : string interpolation
    // Guid.NewGuid() generates a fresh identifier, where ":N" formats it without hyphens.
    // Each test run gets its own object key, so it can upload and clean up its own object.
    var storageKey = $"integration-test/{Guid.NewGuid():N}.txt";
    byte[] expectedBytes = [65, 66, 67];

    // "new MemoryStream(expectedBytes)" : gives the storage provider a stream it can read.
    // The stream starts a position 0, so the upload can read all bytes.
    using var content = new MemoryStream(expectedBytes);

    try
    {
      // Act: send the bytes to MinIO
      // "storageKey" : says where in the bucket to put the object.
      // "content" : supplies the bytes.
      // "text/plain" : MIME
      // "await" : waits for the upload complete before the test tries to read it.
      await storage.UploadAsync(storageKey, content, "text/plain");

      // Assert
      // Asks MinIO for the object at that same bucket and key (based on those two pass-in arguments)
      // "response" : this is the SDK response
      // its ".ResponseStream" is where you read the downloaded bytes
      using var response = await client.GetObjectAsync(bucketName, storageKey);

      // "new MemoryStream()" : creates an empty destination in memory
      using var buffer = new MemoryStream();

      // "response.ResponseStream.CopyToAsync(buffer)" : reads from the response stream and writes into "buffer"
      await response.ResponseStream.CopyToAsync(buffer);
      Assert.Equal(expectedBytes, buffer.ToArray());
    }
    finally
    {
      await client.DeleteObjectAsync(bucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_KeyIsExists()
  {
    // Arrange
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, bucketName);

    // Prepare a file for upload & upload the file
    var storageKey = $"integration-test/{Guid.NewGuid():N}.txt";

    byte[] fileBytes = [65, 66, 67];
    using var uploadFileContent = new MemoryStream(fileBytes);

    await storage.UploadAsync(storageKey, uploadFileContent, "text/plain");

    // Prepare a second file to upload into the "storageKey" to test for duplication
    byte[] secondFileBytes = [68, 69, 70];
    using var secondFileContent = new MemoryStream(secondFileBytes);

    // Assert
    try
    {
      // Asserts that by upload a new file into an existing storageKey
      // will causing MinIO to returns `412 Precondition Failed`
      // S3CompatibleObjectStorage converts MinIO's `412 Precondition Failed` into `IOException`.
      await Assert.ThrowsAsync<IOException>(
        () => storage.UploadAsync(storageKey, secondFileContent, "text/plain")
      );

      // Asserts that the original file is not overwritten
      using var response = await client.GetObjectAsync(bucketName, storageKey);
      using var buffer = new MemoryStream();
      await response.ResponseStream.CopyToAsync(buffer);

      Assert.Equal(fileBytes, buffer.ToArray());
    }
    finally
    {
      await client.DeleteObjectAsync(bucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DownloadAsync_TestOnExistStorageKey()
  {
    // Arrange
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, bucketName);

    // Prepare a file for upload & upload the file
    var storageKey = $"integration-test/{Guid.NewGuid():N}.txt";

    byte[] fileBytes = [65, 66, 67];
    using var uploadFileContent = new MemoryStream(fileBytes);

    await storage.UploadAsync(storageKey, uploadFileContent, "text/plain");

    // Act
    try
    {
      using var downloadedFileStream = await storage.DownloadAsync(storageKey);
      using var buffer = new MemoryStream();
      await downloadedFileStream.CopyToAsync(buffer);

      // Assert
      Assert.Equal(buffer.ToArray(), fileBytes);
    }
    finally
    {
      await client.DeleteObjectAsync(bucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DeleteAsync_TestOnExistStorageKey()
  {
    // Arrange
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, bucketName);

    // Prepare a file for upload & upload the file
    var storageKey = $"integration-test/{Guid.NewGuid():N}.txt";

    byte[] fileBytes = [65, 66, 67];
    using var uploadFileContent = new MemoryStream(fileBytes);

    await storage.UploadAsync(storageKey, uploadFileContent, "text/plain");

    // Act
    await storage.DeleteAsync(storageKey);

    // Assert
    var error = await Assert.ThrowsAsync<NoSuchKeyException>(async () =>
    {
      using var response = await client.GetObjectAsync(bucketName, storageKey);
    });

    Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
  }
}
