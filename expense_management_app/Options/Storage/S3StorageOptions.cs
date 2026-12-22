namespace expense_management_app.Options.Storage;

public sealed class S3StorageOptions
{
  public const string SectionName = "Storage:S3";
  public string Region{ get; set; } = string.Empty;
  public string BucketName { get; set; } = string.Empty;
}