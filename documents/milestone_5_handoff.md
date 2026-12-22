# Milestone 5 Engineering Handoff - Object Storage

## Scope And Claim Legend

- **VERIFIED** Supported by repository code, a recorded command result, or explicit manual-test evidence. The verification section says which kind of evidence supports each claim.
- **PARTIAL** Implemented in part or verified only under specific conditions.
- **PLANNED** Deferred work.
- **UNVERIFIED** No successful run or other direct evidence was recorded.

This handoff follows the earlier engineering handoffs. The review questions at the end are in Vietnamese for quick revision.

## Goal

Move receipt file operations behind a storage interface. Keep receipt metadata in PostgreSQL and write the file bytes to local disk, MinIO, or Amazon S3 according to the backend selected at startup. Preserve receipt ownership checks and allow authorized users to download their files through the API.

## Features Actually Completed

- **VERIFIED** Defined `IObjectStorage` with `UploadAsync`, `DownloadAsync`, and `DeleteAsync`. The interface uses a storage key and streams for file operations.
- **VERIFIED** Extracted disk operations into `LocalObjectStorage`. It resolves keys under a configurable root, creates parent directories, writes without overwriting an existing file, and attempts to remove a partial file if copying fails.
- **VERIFIED** Ran MinIO AIStor locally with Docker Compose, a persistent volume, and license configuration. Created a private development bucket in Amazon S3 and verified access with the `expense-dev` AWS CLI profile.
- **VERIFIED** Added typed settings and DI selection for `Local`, `Minio`, and `S3`. The default is Local when `Storage:Provider` is absent.
- **VERIFIED** Used one `S3CompatibleObjectStorage` implementation for MinIO and AWS S3. It uses the configured SDK client and bucket for object operations.
- **VERIFIED** Routed receipt upload and delete through the abstraction and added `GET /receipts/{receiptId}/download`. The download action checks ownership and returns a file response using the saved content type and original filename.
- **VERIFIED** Kept the Milestone 4 metadata schema, including `StorageKey`, `ContentHash`, `FileSize`, and `CreatedAt`. The controller generates keys with a user prefix, date component, GUID, and file extension.

## Features Partially Completed

- **PARTIAL** Backend switching works for selecting where the app writes new files. Existing rows store a key with no provider or bucket identity, so they cannot direct the app to a previous backend after a switch.
- **PARTIAL** Deletion removes the metadata row for an owned, pending receipt and then attempts storage cleanup. If object deletion fails after the database change, the API logs the error and can still return `204`.
- **PARTIAL** Upload attempts to delete the stored object if the PostgreSQL save fails. This is a compensating action across two systems. No end-to-end fault-injection test was recorded for this failure path.

## Architecture And Design Decisions

| Decision | Reason |
| --- | --- |
| Controller depends on `IObjectStorage` | The controller owns receipt authorization, upload validation, and metadata. Storage implementations receive the key and handle file operations. |
| Use `Stream` at the storage boundary | `IFormFile` belongs to ASP.NET Core request binding. The controller opens a stream for the provider. Tests can supply a `MemoryStream` with known bytes. |
| Resolve a server-generated key in the provider | Local turns the key into a filesystem path. MinIO and S3 use it as an object key inside a bucket. The original filename remains available for display and download. |
| Share the S3-compatible implementation | All three operations use the same AWS SDK calls and request data. MinIO supplies a custom endpoint, path-style addressing, and MinIO credentials. AWS S3 supplies the AWS region and uses SDK credential resolution. |
| Bind options for the selected backend | Typed options map configuration to C# properties. Startup validation catches blank settings for that backend. An actual storage request verifies connectivity and permissions. |
| Register the SDK client as singleton | Each running API has a DI container and shares one SDK client across its requests. The client holds connection configuration while each operation supplies its own object key and stream. |
| Register `IObjectStorage` as scoped | DI reuses the storage object within the same HTTP request. This follows the Local registration. The factory reads the bucket name from options and passes it to the constructor with the shared client. |
| Use a conditional write for object uploads | `IfNoneMatch = "*"` asks the server to create the object only if the key is unused. The provider translates a `412 Precondition Failed` into `IOException`. Local uses `FileMode.CreateNew` to preserve an existing file. |
| Keep the S3 bucket private and stream through the API | The API checks which user owns the receipt. The AWS identity used by the backend authorizes SDK calls to S3. The client receives file bytes and a suggested filename. |

## Alternatives Considered

- **Separate MinIO and S3 classes.** The initial design had both. The implemented upload, download, and delete logic fit a shared class with two client configurations. A separate implementation would make sense if a backend needed different behavior.
- **Choose a storage backend per user or receipt.** The implemented mode takes its selection from server configuration. Supporting reads across backends would require recording where each receipt was written and resolving that backend for download and delete.
- **Signed URL download.** The current endpoint streams through the API after checking ownership. Signed URLs remain a possible follow-up for direct client downloads.
- **Soft delete.** Hard delete fits the current pending-receipt flow. A restore or retention requirement would call for a separate data and object lifecycle design.

## Problems And Bugs Encountered

| Symptom | Diagnosis and resolution |
| --- | --- |
| MinIO test could not find credentials already listed in `.env` | Docker Compose read the file for its own configuration. The test process needed the variables supplied explicitly. `scripts/test-minio.ps1` reads the resolved Compose values and starts the filtered test. |
| Download assertion showed `MD5Stream` versus `MemoryStream` | The assertion was comparing stream objects. Copying the response to a memory stream and comparing its byte array verified the contents. |
| `new AmazonS3Client(region)` failed to compile when `region` was a string | `RegionEndpoint.GetBySystemName(...)` maps the region code to the type expected by the constructor. |
| IAM Identity Center was unavailable in the AWS Free project | Kept the Free plan and used `aws login --profile expense-dev` for temporary credentials. Added `AWSSDK.Signin` for the .NET SDK. |
| S3 test could not load `AWSSDK.Signin`, then could not refresh credentials in the sandbox | Restored the test project to refresh its dependency assets. The live test subsequently passed with network access. |
| Postman upload returned `400` with “The File field is required” | The form field was named `test_file_1`. Changing the multipart key to `file` let ASP.NET Core bind `CreateReceiptRequest.File`. |
| Access token expired before the manual delete | Called the existing `POST /auth/refresh` endpoint and used the new access token. The auth endpoint was already part of the app. |

## Debugging And Resolution Approach

1. Verify the AWS identity with `sts get-caller-identity` and the bucket with `s3api head-bucket`.
2. Upload, download, compare, and delete a uniquely named CLI test object. This isolates the account, bucket, and permissions from the API.
3. Test the storage class directly against each backend. Use the SDK to arrange or inspect remote state so one method under test does not depend on another method in the same class.
4. Use Postman against the running API in S3 mode. Confirm both the HTTP response and the actual bucket state.

## Technical Concepts Learned Or Demonstrated

- Dependency inversion, constructor injection, typed options, and DI factories. In `serviceProvider => { ... }`, the full expression is the factory and `serviceProvider` is its input.
- Service lifetimes. If Alice sends an upload and a download to one running API, each HTTP request has its own scope. The two scopes can share the same SDK client. A second running API has its own container and client.
- Stream ownership. The upload caller provides a readable stream and disposes it. Download returns a stream for the caller or HTTP response to consume. A stream comparison should read the bytes first.
- Storage keys versus paths. A key can be passed to any provider. Local code resolves paths and checks containment. S3 interprets slash-separated prefixes as part of the key.
- Profile versus AWS identity. `expense-dev` names a local profile. AWS issued a temporary session for `AccountFullAccessRole` during this test. `TryGetAWSCredentials(..., out var credentials)` returns a Boolean and assigns credentials through `out`.
- Authorization at two layers. The API checks receipt ownership. AWS evaluates the permissions of the identity that makes the storage request.

## Code And Components Implemented By Hayden

- Wrote and iterated on `IObjectStorage`, the local implementation and tests, the receipt controller integration, and the MinIO implementation and tests with mentor guidance.
- Configured MinIO in Compose, created the AWS development bucket, configured the AWS CLI session, and performed the CLI and Postman checks.
- Added the S3 options and configuration, worked through the S3 DI branch, and renamed the shared implementation to `S3CompatibleObjectStorage`.

## Areas Where Codex Provided Substantial Guidance

- Explained storage keys, local path resolution, async streams and disposal, conditional uploads, DI factories and lifetimes, and AWS profiles.
- Supplied implementation and test examples for the local and MinIO work and step-by-step DI wiring for both remote backends.
- Guided AWS setup, diagnosed CLI and request binding issues, reviewed the rename, and added study comments and documentation on request.

## Work Not Fully Claimable As Independently Designed

- Codex authored the four AWS S3 storage integration tests at Hayden's request, using Hayden's MinIO test suite as the reference. Hayden can explain the test design as review and learning work.
- The provider abstraction, compensation flow, DI lifetimes, AWS login approach, and testing strategy were discussed and refined with Codex guidance.

## Tests, Validation, Security, And Error Handling

| Layer | Coverage and evidence |
| --- | --- |
| Local storage | Five tests recorded green. Coverage includes upload, duplicate-key protection, download, delete, and deleting a missing file. |
| Receipt API integration | Tests cover metadata and bytes on upload, duplicate content for the same user, deletion of an owned pending receipt, download by the owner, and `404` for another user. The two download tests were reported green. |
| MinIO | Direct tests cover new and duplicate uploads, download, and delete. The conversation confirms green results for the first three. A fresh run of the complete MinIO suite was not recorded during handoff verification. |
| Amazon S3 | Codex ran all four storage integration tests against the real AWS development bucket. **4 passed, 0 failed.** Each test used a unique key and attempted to clean it up in `finally`. |
| AWS CLI | Hayden observed successful bucket access, upload, download with matching text, and delete followed by `404` on the same key. |
| Postman with API in S3 mode | Hayden observed `201` and a PDF in the bucket, then `200` and the returned PDF. After refreshing the app token and deleting the receipt, the object was gone and the receipt GET returned `404`. |

The S3 bucket had Block Public Access enabled. The `ExpenseReceiptsDevAccess` policy describes bucket-scoped Put, Get, and Delete access. The verified development session used the broader project role, and the custom policy was unattached. A least-privilege deployment was not verified.

## Refactors And Why They Happened

- Moved local file operations out of `ReceiptsController` so receipt business rules could use the same storage contract in every mode.
- Reopened the upload stream after hashing so the storage write starts at the first byte.
- Renamed `MinioObjectStorage` to `S3CompatibleObjectStorage` once both DI branches used it. Kept the MinIO test class name to identify the backend it exercises and preserve the script filter.

## Remaining Technical Debt And Unfinished Work

- **PLANNED** Save storage provider identity per receipt and design a migration. A key alone cannot tell which backend holds a legacy file. If the configured bucket or local root can change independently, the design also needs to preserve a way to resolve that original location.
- **PLANNED** Add signed URLs and soft deletion if the application needs those workflows.
- **PLANNED** Add tests for failed database saves after upload and failed object cleanup after deletion. Decide whether retries or reconciliation are needed before relying on this flow in production.
- **PARTIAL** Download maps missing local files to `404`. The current catch targets local filesystem exceptions. A missing remote object with surviving database metadata needs a consistent API mapping and an integration test.
- **UNVERIFIED** Production deployment, a least-privilege AWS runtime identity, and migration of existing receipt files.

## Evidence Files

- [Milestone 5 notes and checklist](milestone_5_note.md)
- [Storage interface](../expense_management_app/Services/Storage/IObjectStorage.cs)
- [Local implementation](../expense_management_app/Infrastructure/Storage/LocalObjectStorage.cs) and [S3-compatible implementation](../expense_management_app/Infrastructure/Storage/S3CompatibleObjectStorage.cs)
- [Provider selection and DI factories](../expense_management_app/Infrastructure/DependencyInjection.cs)
- [Receipt controller](../expense_management_app/Controllers/ReceiptsController.cs) and [receipt metadata](../expense_management_app/Models/Receipts/Receipt.cs)
- [Development configuration](../expense_management_app/appsettings.Development.json), [Docker Compose](../docker-compose.yml), and [MinIO test script](../scripts/test-minio.ps1)
- [Local tests](../expense_management_app.Tests/Integration/LocalObjectStorageTests.cs), [MinIO tests](../expense_management_app.Tests/Integration/MinioObjectStorageTest.cs), [S3 tests](../expense_management_app.Tests/Integration/S3ObjectStorageTest.cs), and [receipt API tests](../expense_management_app.Tests/Integration/ReceiptTests.cs)

## Verification Commands And Results

Run from the repository root. Live S3 tests expect the `expense-dev` profile and create and clean up test objects in the configured development bucket.

```powershell
dotnet build .\expense_management_app.Tests\expense_management_app.Tests.csproj
dotnet test .\expense_management_app.Tests\expense_management_app.Tests.csproj --filter "FullyQualifiedName~LocalObjectStorageTests"
pwsh -NoProfile -File .\scripts\test-minio.ps1
aws login --profile expense-dev
aws sts get-caller-identity --profile expense-dev
dotnet test .\expense_management_app.Tests\expense_management_app.Tests.csproj --filter "FullyQualifiedName~S3ObjectStorageTests"
```

The build after completing the S3 tests reported zero warnings and zero errors. The recorded live S3 run passed all four tests. This handoff was prepared from repository inspection and prior evidence. No new suite was run for the handoff.

To reproduce the API check, start PostgreSQL and launch the API in S3 mode from the same PowerShell session where the environment variables are set.

```powershell
docker compose up -d db
$env:Storage__Provider = "S3"
$env:AWS_PROFILE = "expense-dev"
dotnet run --project .\expense_management_app\expense_management_app.csproj --launch-profile https
```

In Postman, authenticate with an app test account. Upload a sample PDF or image using multipart field `file`, keep the returned receipt ID, download through `/receipts/{id}/download`, then delete through `/receipts/{id}`. Confirm the current object is gone and the same owner gets `404` when looking up the receipt.

## Review Questions

1. **Tại sao có ba backend và hai class storage?** Local thao tác với file trên đĩa. MinIO và S3 dùng chung các lệnh object qua AWS SDK. Client và bucket do DI truyền vào quyết định request đi đâu.
2. **Tại sao có cả singleton và scoped?** Mỗi bản API dùng chung một SDK client. Mỗi HTTP request có scope riêng và nhận storage object của scope đó khi cần.
3. **Vì sao API vẫn có thể trả `204` khi object còn trên S3?** Code xoá metadata trước, sau đó thử xoá object. Nếu bước sau lỗi, API ghi log. Vì vậy lúc test phải kiểm tra cả API lẫn bucket.
4. **Nếu ngày mai đổi từ Local sang S3, receipt cũ sẽ được tìm ở đâu?** Bản API đang chạy tra key ở backend được cấu hình. Muốn đọc từ nhiều kho thì cần metadata chỉ nơi đã ghi file và logic chọn kho theo bản ghi.
5. **Vì sao test upload đọc lại bằng SDK?** Phần Act gọi `UploadAsync` của class mình viết. Dùng SDK để Assert giúp xác nhận object và byte đã được lưu mà không phụ thuộc vào `DownloadAsync` của cùng class.

## Exclusions

Production rollout, infrastructure as code, signed URLs, soft delete, multi-backend routing for existing receipts, and storage migrations are outside the completed Milestone 5 scope.
