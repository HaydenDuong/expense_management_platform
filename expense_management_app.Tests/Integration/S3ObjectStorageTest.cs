using System.Net;
using Amazon;
using Amazon.Runtime.CredentialManagement;
using Amazon.S3;
using Amazon.S3.Model;
using expense_management_app.Infrastructure.Storage;
using Xunit;

namespace ExpenseManagement.Tests.Integration;

public class S3ObjectStorageTests
{
  private const string BucketName = "expense-receipts-dev-589362962619-ap-southeast-2-an";

  private static AmazonS3Client CreateClient()
  {
    // Tạo đối tượng của AWS SDK để tra cứu profile đã lưu trên máy.
    // "expense-dev" là tên profile mình chọn khi chạy aws login --profile expense-dev.
    var profiles = new CredentialProfileStoreChain();

    // Một lời gọi này cho mình hai kết quả:
    // 1. Giá trị bool được return báo có lấy được credentials từ profile hay không.
    // 2. out var credentials khai báo biến credentials ngay trong lời gọi.
    //    Method gán giá trị vào biến đó để mình có thể dùng sau lời gọi.
    //
    // Ví dụ: bool success = int.TryParse("42", out var number);
    // success nhận true qua return, còn number nhận 42 qua out.
    //
    // Dấu ! đảo kết quả bool. Nếu method trả false, điều kiện if thành true
    // và throw dừng helper. Nếu trả true, mình đi tiếp và dùng credentials
    // đã được gán để tạo AmazonS3Client bên dưới.
    if (!profiles.TryGetAWSCredentials("expense-dev", out var credentials))
    {
      throw new InvalidOperationException(
        "Cannot access expense-dev. Please run aws login --profile expense-dev before retry."
      );
    }

    // Constructor cần một RegionEndpoint. GetBySystemName chuyển mã vùng
    // dạng string thành object mà SDK dùng để chọn endpoint AWS S3.
    var region = RegionEndpoint.GetBySystemName("ap-southeast-2");

    // credentials xác định danh tính AWS dùng để gửi request.
    // region cho SDK biết endpoint của vùng nào cần gọi.
    return new AmazonS3Client(credentials, region);
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_WhenKeyIsNew_StoresExpectedBytes()
  {
    // Arrange: tạo client, storage và dữ liệu mà lần upload này sẽ dùng.
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, BucketName);

    // Mỗi lần chạy có key riêng. :N định dạng GUID thành chuỗi không có dấu gạch ngang.
    var storageKey = $"s3-smoke-tests/{Guid.NewGuid():N}.txt";
    byte[] expectedBytes = [65, 66, 67];
    using var content = new MemoryStream(expectedBytes);

    try
    {
      // Act: dùng class đang được test để gửi dữ liệu lên S3.
      await storage.UploadAsync(storageKey, content, "text/plain");

      // Assert: đọc object trực tiếp bằng SDK để kiểm tra riêng hành vi upload.
      // ResponseStream cho mình đọc byte từ S3. MemoryStream gom các byte
      // vào bộ nhớ để ToArray() lấy mảng byte ra cho Assert.Equal so sánh.
      using var response = await client.GetObjectAsync(BucketName, storageKey);
      using var downloadedContent = new MemoryStream();
      await response.ResponseStream.CopyToAsync(downloadedContent);

      Assert.Equal(expectedBytes, downloadedContent.ToArray());
    }
    finally
    {
      // Cleanup chạy cả khi Assert thất bại. Chỉ xoá key do lần test này tạo.
      await client.DeleteObjectAsync(BucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task UploadAsync_WhenKeyExists_ThrowsAndPreservesOriginalBytes()
  {
    // Arrange: ghi object gốc bằng SDK để có sẵn một key trên S3.
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, BucketName);
    var storageKey = $"s3-smoke-tests/{Guid.NewGuid():N}.txt";
    byte[] originalBytes = [65, 66, 67];
    using var originalContent = new MemoryStream(originalBytes);
    using var replacementContent = new MemoryStream(new byte[] { 68, 69, 70 });

    try
    {
      await client.PutObjectAsync(new PutObjectRequest
      {
        BucketName = BucketName,
        Key = storageKey,
        InputStream = originalContent
      });

      // Act + Assert: lambda trả về Task cho xUnit chờ. Provider đổi lỗi
      // 412 Precondition Failed của S3 thành IOException.
      await Assert.ThrowsAsync<IOException>(
        () => storage.UploadAsync(storageKey, replacementContent, "text/plain")
      );

      // Đọc lại bằng SDK để xác nhận nội dung gốc vẫn còn nguyên.
      using var response = await client.GetObjectAsync(BucketName, storageKey);
      using var downloadedContent = new MemoryStream();
      await response.ResponseStream.CopyToAsync(downloadedContent);

      Assert.Equal(originalBytes, downloadedContent.ToArray());
    }
    finally
    {
      await client.DeleteObjectAsync(BucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DownloadAsync_WhenKeyExists_ReturnsExpectedBytes()
  {
    // Arrange: dùng SDK để tạo object, chuẩn bị đầu vào cho DownloadAsync.
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, BucketName);
    var storageKey = $"s3-smoke-tests/{Guid.NewGuid():N}.txt";
    byte[] expectedBytes = [65, 66, 67];
    using var content = new MemoryStream(expectedBytes);

    try
    {
      await client.PutObjectAsync(new PutObjectRequest
      {
        BucketName = BucketName,
        Key = storageKey,
        InputStream = content
      });

      // Act: await lấy stream từ Task<Stream>. await using dọn stream
      // bất đồng bộ khi ra khỏi khối try, sau khi mình đã đọc xong.
      await using var downloadedStream = await storage.DownloadAsync(storageKey);
      using var buffer = new MemoryStream();
      await downloadedStream.CopyToAsync(buffer);

      // Assert: so sánh các byte đã đọc từ stream với dữ liệu gốc.
      Assert.Equal(expectedBytes, buffer.ToArray());
    }
    finally
    {
      await client.DeleteObjectAsync(BucketName, storageKey);
    }
  }

  [Fact]
  [Trait("Category", "Integration")]
  public async Task DeleteAsync_WhenKeyExists_RemovesObject()
  {
    // Arrange: tạo một object thử nghiệm bằng SDK để có thứ cần xoá.
    using var client = CreateClient();
    var storage = new S3CompatibleObjectStorage(client, BucketName);
    var storageKey = $"s3-smoke-tests/{Guid.NewGuid():N}.txt";
    using var content = new MemoryStream(new byte[] { 65, 66, 67 });

    try
    {
      await client.PutObjectAsync(new PutObjectRequest
      {
        BucketName = BucketName,
        Key = storageKey,
        InputStream = content
      });

      // Act: gọi phương thức mình đang kiểm thử.
      await storage.DeleteAsync(storageKey);

      // Assert: thử đọc lại cùng key qua SDK. Nếu GET bất ngờ thành công,
      // using vẫn dọn response và xUnit sẽ báo vì thiếu exception mong đợi.
      var error = await Assert.ThrowsAsync<NoSuchKeyException>(async () =>
      {
        using var response = await client.GetObjectAsync(BucketName, storageKey);
      });

      Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
    }
    finally
    {
      // Nếu Act hoặc Assert lỗi thì test vẫn thử dọn đúng key của mình.
      await client.DeleteObjectAsync(BucketName, storageKey);
    }
  }
}
