using Amazon.S3;
using Amazon.S3.Model;
using expense_management_app.Services.Storage;

namespace expense_management_app.Infrastructure.Storage;

public sealed class S3CompatibleObjectStorage : IObjectStorage
{
  // "readonly" : this field can be assigned during construction 
  // and keep those values for the life of this provider instance
  private readonly IAmazonS3 _client;
  private readonly string _bucketName;

  // The constructor remembers the client and bucket
  // "IAmazonS3" is the SDK's interface for sending S3 requests.
  // DI or the test creates the client and passes it in. A client configured
  // with the MinIO endpoint calls MinIO. An AWS-configured client calls Amazon S3.
  public S3CompatibleObjectStorage(IAmazonS3 client, string bucketName)
  {
    _client = client;
    _bucketName = bucketName;
  }

  public async Task UploadAsync(
    string storageKey,
    Stream content,
    string contentType, 
    CancellationToken cancellationToken = default)
  {

    // The checks run before any network request
    // The cancellationToken check : stops an already-cancelled operation. 
    cancellationToken.ThrowIfCancellationRequested();

    // The following Argument Checks require a key, a stream, and a content type
    ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

    ArgumentNullException.ThrowIfNull(content);

    // "CanRead" : checks that the SDK can read bytes
    // "CanSeek" : checks that the stream support position and length operations used for this this single-request upload.
    // a.k.a: "Can I move to a different position in this stream"
    
    // e.g 1: A MemoryStream can go back
    // Imagine a stream containing [10, 20, 30]. Its "Position" tells you the offset of the next byte you'll read. Position 0 = first byte
    // using var content = new MemoryStream(new byte[] { 10, 20, 30 });
    // Console.WriteLine(content.CanSeek);    // True
    // Console.WriteLine(content.Position);   // 0
    // Console.WriteLine(content.ReadByte()); // 10
    // Console.WriteLine(content.Position);   // 1
    // content.Position = 0;                 // Go back to the beginning
    // Console.WriteLine(content.ReadByte()); // 10 again
    // Without "content.Position = 0", the second "ReadByte()" would give "20"
    // we can jump forward by setting "content.Position = 2" => the next read would give "30"
    // Note: a regular file opened with "File.OpenRead(...) also supports seeking

    // e.g 2: a Network Stream can be readable and forward-only
    // A "NetworkStream" can give you incoming bytes in order - once you read past a byte, this stream has no rewind operation.
    // Try to assigning "Position = 0" will throws "NotSupportedException".
    // If you need the previous bytes again, your code can keep a copy, e.g in a MemoryStream

    // This line reads as: "Reject the stream if it can't be read, or if it can't be repositioned"
    // A Network Stream can pass the first check and fail the second one.
    if (!content.CanRead || !content.CanSeek)
    {
      throw new ArgumentException(
        "This upload requires a readable, seekable stream.", nameof(content)
      );
    }

    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    // "new PutObjectRequest" : describes the upload ( a C# object initializer)
    // Creating it prepares the request in memory
    var request = new PutObjectRequest
    {
      // "BucketName" comes from the selected provider's settings.
      // In MinIO mode, for example, it is "expense-management-app-receipts-storage".
      BucketName = _bucketName,

      // "Key" : full object name inside the above bucket, e.g "receipts/7/2026/12/abc.pdf"
      Key = storageKey,

      // Supplies the bytes and contentType of the file
      InputStream = content,
      ContentType = contentType,

      // This property makes this a conditional write
      // It asks the storage server to accept the upload if the "Key" is unused.
      // This check happens as part of the write, so 2 callers can't both pass a separate existence check and then overwrite each other.
      // "IfNoneMatch" = a general-purpose HTTP setting
      // "*" : means any existing object at the "Key" you specified
      // Sum-up: "only write if there's nothing at this Key"
      IfNoneMatch = "*",

      // "AutoCloseStream = false" : lets the caller retian responsibility for disposing the stream
      AutoCloseStream = false,

      // Tells the SDK to start at the position the caller supplied
      // For a whole receipt, supply a fresh stream a position 0
      AutoResetStreamPosition = false,
    };

    try
    {
      // MinIO's "PutObject" taking a lock for the bucket and object key before checking the precondition
      // then holding it until the operation exists.
      // If the key starts empty and both request A and B use "If-None-Match: *", only one of them can successfully create the object
      // Either one of them, order of request arrival is trivial.
      await _client.PutObjectAsync(request, cancellationToken);
    }
    
    // When the storage server returns "412 Precondition Failed", the "when" filter catches that specific response and translates it into an "IOException"
    // matching the duplicate-key exception that the local test expects.
    // [Cont. from above] Say request A wins:
    // 1. A checks the key, see it's empty, and stores its bytes.
    // 2. B checks the same key, now sees A's object, and gets "412 Precondition Failed" => request A's byte stay intact 
    catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed)
    {
      throw new IOException(
        $"An object already exists at storage key '{storageKey}'.", ex
      );
    }
  }

  // Note:
  // LocalObjectStorage : opens a file on disk (this is a synchronous action) => So using "Task.FromResult(stream)"
  // S3CompatibleObjectStorage: this storage provider asks the SDK to open a network response for a bucketName and storageKey
  // the SDK makes a network request => So must use "async Task<Stream>" and "await"
  public async Task<Stream> DownloadAsync(
    string storageKey,
    CancellationToken cancellationToken = default)
  {
    cancellationToken.ThrowIfCancellationRequested();

    ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

    var response = await _client.GetObjectAsync(
      _bucketName,
      storageKey,
      cancellationToken
    );

    return response.ResponseStream;
  }

  public async Task DeleteAsync(
    string storageKey,
    CancellationToken cancellationToken = default)
  {
    cancellationToken.ThrowIfCancellationRequested();

    ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

    await _client.DeleteObjectAsync(
      _bucketName,
      storageKey,
      cancellationToken
    );
  }
}
