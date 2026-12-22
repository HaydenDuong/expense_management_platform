namespace expense_management_app.Options.Storage;

public sealed class MinioStorageOptions
{
  public const string SectionName = "Storage:Minio";
  public string Endpoint { get; set; } = string.Empty;
  public string BucketName { get; set; } = string.Empty;
  public string AuthenticationRegion { get; set; } = "us-east-1";
}