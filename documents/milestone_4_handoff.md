# Milestone 4 Engineering Handoff - Receipt Upload Module

## Scope And Claim Legend

- VERIFIED: Supported by repository files, migrations, or explicit conversation evidence.
- PARTIAL: Implemented or discussed in part, but incomplete, not fully validated, or not covered by tests.
- PLANNED: Documented or discussed as future work, but not implemented.
- UNVERIFIED: Claimed or implied but not confirmed from repository evidence.

This handoff is factual project-audit material. It is not resume copy.

## Goal

- VERIFIED: Add a receipt upload module that allows authenticated users to upload receipt files and register receipt metadata for later processing.
- VERIFIED: Model receipt ownership, upload metadata, storage location, file validation requirements, and receipt processing status.
- VERIFIED: Implement the Milestone 4 receipt API surface: `POST /receipts`, `GET /receipts`, `GET /receipts/{id}`, and `DELETE /receipts/{id}`.
- VERIFIED: Implement local receipt file persistence for the learning-project stage before Milestone 5 object-storage abstraction.

Evidence:

- `README.md`
- `documents/milestone_4_note.md`
- `expense_management_app/Models/Receipts/Receipt.cs`
- `expense_management_app/Models/Receipts/ReceiptStatus.cs`
- `expense_management_app/Infrastructure/Persistence/AppDbContext.cs`
- `expense_management_app/Migrations/20260814002125_AddReceiptUploadModule.cs`
- `expense_management_app/Contracts/Receipts/`
- `expense_management_app/Controllers/ReceiptsController.cs`

## Features Actually Completed

- VERIFIED: Added `Receipt` entity under `expense_management_app/Models/Receipts/Receipt.cs`.
- VERIFIED: Added `ReceiptStatus` enum under `expense_management_app/Models/Receipts/ReceiptStatus.cs`.
- VERIFIED: Added receipt properties for:
  - `Id`
  - `AppUserId`
  - `AppUser`
  - `Status`
  - `OriginalFileName`
  - `StorageKey`
  - `ContentType`
  - `ContentHash`
  - `FileSize`
  - `CreatedAt`
  - `UpdatedAt`
- VERIFIED: Added `DbSet<Receipt>` to `AppDbContext`.
- VERIFIED: Added `AppUser.Receipts` navigation collection.
- VERIFIED: Configured one-to-many relationship from `AppUser` to `Receipt`.
- VERIFIED: Configured cascade delete from `AppUser` to owned receipts.
- VERIFIED: Configured required receipt metadata fields in EF Core.
- VERIFIED: Configured max lengths:
  - `OriginalFileName`: 320
  - `StorageKey`: 1024
  - `ContentType`: 100
  - `ContentHash`: 64
- VERIFIED: Configured normal query indexes on `(AppUserId, CreatedAt)` and `(AppUserId, Status)`.
- VERIFIED: Configured unique composite index on `(AppUserId, ContentHash)`.
- VERIFIED: Generated migration `AddReceiptUploadModule`.
- VERIFIED: Migration creates `Receipts` table with expected foreign key and indexes.
- VERIFIED: User reported applying the database migration, and subsequent manual endpoint testing was reported successful.
- VERIFIED: Added receipt API contract files:
  - `CreateReceiptRequest`
  - `ReceiptResponse`
  - `ReceiptListResponse`
  - `ReceiptQueryParameters`
- VERIFIED: Added `ReceiptsController`.
- VERIFIED: Implemented authenticated `GET /receipts`.
- VERIFIED: Implemented authenticated `GET /receipts/{receiptId}`.
- VERIFIED: Implemented authenticated `POST /receipts`.
- VERIFIED: Implemented authenticated `DELETE /receipts/{receiptId}`.
- VERIFIED: Implemented current-user ownership scoping for receipt list, get-by-id, create, and delete operations.
- VERIFIED: Implemented receipt list pagination with page minimum and page-size clamping.
- VERIFIED: Implemented receipt list filtering by created timestamp range and nullable receipt status.
- VERIFIED: Implemented receipt list sorting by `createdAt`, `fileSize`, `status`, and `originalFileName`.
- VERIFIED: Implemented upload validation for missing/empty file.
- VERIFIED: Implemented upload file size validation with a 10 MB business limit.
- VERIFIED: Added `[RequestSizeLimit(10 * 1024 * 1024)]` to protect the HTTP request pipeline for upload requests.
- VERIFIED: Implemented extension allow-list validation for `.jpg`, `.jpeg`, `.png`, and `.pdf`.
- VERIFIED: Implemented MIME type allow-list validation for JPEG, PNG, and PDF uploads.
- VERIFIED: Implemented simple file signature validation for PDF, PNG, JPG, and JPEG.
- VERIFIED: Implemented SHA-256 content hashing from the uploaded file stream.
- VERIFIED: Implemented duplicate upload prevention check using current user ID plus content hash.
- VERIFIED: Implemented server-generated storage keys using user ID, year/month folders, GUID, and extension.
- VERIFIED: Implemented local file saving under `uploaded-receipts`.
- VERIFIED: Implemented metadata persistence to PostgreSQL after local file save.
- VERIFIED: Implemented cleanup of local file if database metadata save fails after file write.
- VERIFIED: `POST /receipts` returns `201 Created` with `ReceiptResponse`.
- VERIFIED: `DELETE /receipts/{receiptId}` allows deletion only while receipt status is `Pending`.
- VERIFIED: `DELETE /receipts/{receiptId}` removes receipt metadata first, then attempts best-effort local file deletion.
- VERIFIED: Manual testing was reported successful for the Milestone 4 endpoint flow.

## Features Partially Completed

- PARTIAL: File signature validation rejects obvious mismatches between extension and first bytes, but does not prove the entire image/PDF is valid or renderable.
- PARTIAL: Local file storage is implemented directly in the controller. Storage abstraction is intentionally deferred to Milestone 5.
- PARTIAL: Duplicate upload prevention includes a pre-save check and database unique index, but concurrent duplicate uploads may still rely on the database unique constraint and global exception handling rather than a polished conflict response.
- PARTIAL: Delete uses hard delete for metadata and best-effort file cleanup. It does not use a soft-delete/audit workflow.

## Architecture And Design Decisions

- VERIFIED: Receipt model was placed under `Models/Receipts`, matching the module grouping style used by `Models/Identity` and `Models/Expenses`.
- VERIFIED: `ReceiptStatus` was implemented as a separate enum file rather than a string property.
  - Reason: Restrict status to known domain values and avoid typo-driven invalid states.
- VERIFIED: `ReceiptStatus` enum values were explicitly numbered.
  - Reason: EF Core stores enums as integers by default; explicit values reduce risk if enum order changes later.
- VERIFIED: `OriginalFileName`, `StorageKey`, `ContentType`, and `ContentHash` use `required string`.
  - Reason: These are required receipt metadata values known by the application when creating a receipt record.
- VERIFIED: `AppUser` navigation uses `= null!`.
  - Reason: EF Core may populate required navigation properties later through relationship loading.
- VERIFIED: `StorageKey` is modeled as a provider-neutral string rather than a local filesystem path.
  - Reason: Later object storage providers such as MinIO, S3, or Azure Blob Storage can use the same concept.
- VERIFIED: `ContentHash` was added to support duplicate file-content detection.
- VERIFIED: Duplicate prevention was scoped by user using `(AppUserId, ContentHash)`.
  - Reason: The same file content may be valid across different users, but the same user should not upload the exact same file bytes twice.
- VERIFIED: `OriginalFileName` was not used as a unique identity field.
  - Reason: Different files can share a filename, and the same file can be uploaded under different filenames.
- VERIFIED: Query indexes were based on expected access patterns instead of indexing every field.
  - `(AppUserId, CreatedAt)` supports listing current user's receipts by upload time.
  - `(AppUserId, Status)` supports filtering current user's receipts by processing state.
- VERIFIED: Request DTO design separates client-provided input from server-derived metadata.
  - Client provides file only.
  - Server will derive status, filename, storage key, content type, file size, content hash, and timestamps.
- VERIFIED: Response DTO design avoids exposing `AppUserId`, `StorageKey`, `ContentHash`, and navigation properties.
- VERIFIED: `POST /receipts` uses `[FromForm]` because uploaded files are sent as `multipart/form-data`, not JSON.
- VERIFIED: Upload processing treats extension, MIME type, and file signature as separate validation signals.
- VERIFIED: File upload stores actual bytes on local disk while PostgreSQL stores metadata and `StorageKey`.
- VERIFIED: The database is treated as the source of truth for delete. Local file cleanup after metadata deletion is best-effort.
- VERIFIED: File-save and database-save consistency risk is handled in create by deleting the local file if metadata persistence fails.
- VERIFIED: `DELETE /receipts/{receiptId}` rejects non-pending receipts with `409 Conflict`.
- VERIFIED: `DELETE /receipts/{receiptId}` returns `404 NotFound` for missing or non-owned receipts.

## Alternatives Considered

- VERIFIED: String status values were considered implicitly and rejected in favor of an enum.
  - Reason: Strings allow invalid values such as typos, inconsistent casing, or arbitrary text.
  - Chosen approach: `ReceiptStatus` enum with `Pending`, `Processing`, `Completed`, `Failed`, and `Deleted`.
- VERIFIED: Placing `ReceiptStatus` in the same file as `Receipt` was discussed.
  - Reason to reject for this project: Status is likely to be used by controllers, background workers, OCR flow, filtering, and responses.
  - Chosen approach: Separate `ReceiptStatus.cs`.
- VERIFIED: Using `OriginalFileName` as a unique index was considered and rejected.
  - Reason: Filenames are user-provided display metadata, not reliable content identity.
  - Chosen approach: Use `ContentHash` for content identity.
- VERIFIED: Global `ContentHash` uniqueness was not chosen.
  - Reason: Different users may validly upload identical files.
  - Chosen approach: Unique index on `(AppUserId, ContentHash)`.
- VERIFIED: `HasLength(64)` was attempted for exact hash length enforcement and rejected because EF Core `PropertyBuilder<string>` does not provide `HasLength`.
  - Chosen approach: Use `.HasMaxLength(64)` in EF Core and rely on server-side SHA-256 generation/application validation for exact 64-character hex output.
- VERIFIED: Having clients submit all receipt metadata in `CreateReceiptRequest` was rejected.
  - Reason: Status, storage key, content hash, content type, file size, and timestamps should be server-derived or server-validated.
  - Chosen approach: `CreateReceiptRequest` accepts only `IFormFile File`.
- VERIFIED: Metadata-only delete was considered after local file saving existed and rejected for this milestone.
  - Reason: Deleting the database row without deleting the local file leaves orphaned uploaded receipt files.
  - Chosen approach: Delete database metadata first, then attempt best-effort local file deletion.
- VERIFIED: Public `PUT /receipts/{id}` was considered and not implemented.
  - Reason: Receipt metadata is mostly server-derived, and status changes are expected to be internal processing workflow transitions rather than user-editable fields.
  - Chosen approach: Implement only the Milestone 4 API list.
- VERIFIED: Moving `uploaded-receipts` outside the app project folder was discussed as polish/configuration work.
  - Reason: Milestone 5 will introduce object-storage/local-storage abstraction and is the better place to remove hardcoded local path behavior.
  - Chosen approach: Leave local storage as the current learning implementation for Milestone 4.

## Problems And Bugs Encountered

- VERIFIED: Receipt files were initially looked for under `Models/Receipts`, but the first implementation was under singular `Models/Receipt`.
  - Resolution: Folder was renamed to `Models/Receipts` to match namespace and existing module naming style.
- VERIFIED: Initial `Receipt` model omitted `StorageKey`.
  - Resolution: Added `StorageKey` as required metadata.
- VERIFIED: Initial EF index idea used `OriginalFileName` as a unique index.
  - Risk: Would incorrectly block unrelated uploads with the same filename, including across users.
  - Resolution: Replaced with query-focused indexes and unique `(AppUserId, ContentHash)` index.
- VERIFIED: Attempting `.HasLength(64)` caused compile-time error because EF Core does not define that API.
  - Resolution: Kept `.HasMaxLength(64)` and documented exact hash length as an application-level concern.
- VERIFIED: `ReceiptQueryParameters.Status` initially used non-nullable enum.
  - Risk: Missing query value would default to `0`, which is not a defined receipt status.
  - Resolution: Changed to `ReceiptStatus?` so `null` means no status filter.
- VERIFIED: Initial `CreateReceiptRequest` included server-derived metadata.
  - Resolution: Changed request contract to accept only `IFormFile File`.
- VERIFIED: `GET /receipts/{receiptId}` route was initially written as the literal route `"receiptId"` instead of route parameter `"{receiptId}"`.
  - Resolution: Changed the route to `[HttpGet("{receiptId}")]`.
- VERIFIED: Unauthorized branch in `GetOneReceipt` initially called `Unauthorized()` without returning it.
  - Resolution: Changed to `return Unauthorized();`.
- VERIFIED: `ReceiptResponse.FileSize` was initially not projected in one controller response path.
  - Resolution: Added `FileSize = receipt.FileSize` to receipt response mapping.
- VERIFIED: `SortBy` existed in `ReceiptQueryParameters` before controller behavior honored it.
  - Resolution: Added explicit sort switch for `fileSize`, `status`, `originalFileName`, and default `createdAt`.
- VERIFIED: `POST /receipts` initially saved the local file and created a `Receipt` object in memory, but did not call `_context.Receipts.Add(receipt)` and `SaveChangesAsync()`.
  - Resolution: Added metadata persistence to PostgreSQL before returning the response.
- VERIFIED: Delete status comparison initially attempted to compare `ReceiptStatus` to a string-like pending value.
  - Resolution: Compared enum values directly using `receipt.Status != ReceiptStatus.Pending`.
- VERIFIED: PNG file signature validation initially omitted byte `0x47`.
  - Resolution: Corrected PNG signature to `[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]`.

## Debugging And Resolution Approach

- VERIFIED: Used file search to locate receipt files when expected path did not exist.
- VERIFIED: Reviewed EF Core migration before applying it.
- VERIFIED: Checked generated migration for table shape, foreign key, enum storage, string max lengths, and indexes.
- VERIFIED: Compared DTO design against existing expense DTO/controller patterns.
- VERIFIED: Used compiler feedback to identify invalid EF Core API usage (`HasLength`).
- VERIFIED: Discussed query/index behavior before finalizing indexes.
- VERIFIED: Separated metadata fields into display identity (`OriginalFileName`), storage identity (`StorageKey`), and content identity (`ContentHash`).
- VERIFIED: Used `dotnet build --no-restore` during review to verify the project compiled after receipt controller work.
- VERIFIED: Used manual `.http` multipart/form-data requests to test receipt upload behavior.
- VERIFIED: Used manual endpoint testing to verify create/list/get/delete and validation behavior.

## Technical Concepts Learned Or Demonstrated

- VERIFIED: Enum vs string for finite business states.
- VERIFIED: EF Core enum storage as integer by default.
- VERIFIED: Explicit enum numeric values to protect persisted meaning.
- VERIFIED: `required` vs `= null!` for domain properties vs EF navigation properties.
- VERIFIED: Framework-populated values and EF navigation-property materialization.
- VERIFIED: File metadata vs file bytes.
- VERIFIED: Storage key vs local file path.
- VERIFIED: Content hash as file-byte fingerprint.
- VERIFIED: SHA-256 hash concept and 64-character hex representation.
- VERIFIED: Why duplicate detection should use file content rather than filename.
- VERIFIED: Why duplicate detection should usually be scoped by user.
- VERIFIED: Normal database indexes vs unique indexes.
- VERIFIED: Composite index order and query-pattern-based indexing.
- VERIFIED: Why indexes speed reads but add write overhead.
- VERIFIED: Nullable query parameters for optional filters.
- VERIFIED: DTO boundaries for upload endpoints.
- VERIFIED: Server-derived metadata in file upload workflows.
- VERIFIED: Migration review as an engineering habit.
- VERIFIED: `multipart/form-data` request structure, boundaries, and `Content-Disposition` form-field binding.
- VERIFIED: `[FromForm]` binding for `IFormFile`.
- VERIFIED: Difference between request-shape validation (`[Required]`) and explicit upload business validation.
- VERIFIED: Difference between `[RequestSizeLimit]` infrastructure guardrail and manual file-size business validation.
- VERIFIED: GUID-based storage key generation.
- VERIFIED: File stream consumption and why hashing/saving should use fresh reads or reset seekable streams.
- VERIFIED: Local file path construction with `Path.Combine`, `Path.GetDirectoryName`, `Directory.CreateDirectory`, and `System.IO.File.Create`.
- VERIFIED: `System.IO.File` vs ASP.NET controller `File(...)` helper naming conflict.
- VERIFIED: `async`/`await`, `Task<T>`, I/O-bound work, and why awaiting database/file operations matters.
- VERIFIED: `throw;` vs `throw ex;` in cleanup/error paths.
- VERIFIED: Cross-resource consistency problem between local disk and PostgreSQL.
- VERIFIED: Orphaned file vs broken metadata reference failure modes.
- VERIFIED: Basic file magic-number/signature validation.
- VERIFIED: Enum comparison using `ReceiptStatus.Pending`.

## Code And Components Implemented By Hayden

- VERIFIED: Hayden reported creating and revising receipt model files; repository contains the resulting files.
- VERIFIED: Repository contains `expense_management_app/Models/Receipts/Receipt.cs`.
- VERIFIED: Repository contains `expense_management_app/Models/Receipts/ReceiptStatus.cs`.
- VERIFIED: Hayden reported wiring receipt model into `AppDbContext`; repository contains receipt DbSet, configuration, relationship, and indexes.
- VERIFIED: Repository contains `AppUser.Receipts` navigation collection.
- VERIFIED: Hayden reported generating and applying the migration; repository contains generated migration files.
- VERIFIED: Repository contains receipt contract files under `expense_management_app/Contracts/Receipts/`.
- VERIFIED: Repository contains `expense_management_app/Controllers/ReceiptsController.cs`.
- VERIFIED: Hayden reported manually testing the receipt endpoint flow successfully.
- PARTIAL: Authorship of exact code lines is based on conversation and repository state, not commit attribution in this audit pass.

## Areas Where Codex Provided Substantial Guidance

- VERIFIED: Explained why `ReceiptStatus` should be an enum instead of a string.
- VERIFIED: Recommended placing `ReceiptStatus` in a separate file.
- VERIFIED: Explained `UpdatedAt` as status/metadata-change timestamp rather than only PUT-update timestamp.
- VERIFIED: Explained `StorageKey` as a provider-neutral storage identifier.
- VERIFIED: Explained `required` vs `= null!`.
- VERIFIED: Explained EF navigation properties and framework-populated values.
- VERIFIED: Reviewed `Receipt.cs` and identified missing `StorageKey`.
- VERIFIED: Reviewed `AppDbContext` receipt configuration and rejected unique index on `OriginalFileName`.
- VERIFIED: Explained content hashing and duplicate detection using same-user plus same-file-bytes.
- VERIFIED: Explained database indexes using receipt query examples.
- VERIFIED: Recommended `(AppUserId, CreatedAt)`, `(AppUserId, Status)`, and unique `(AppUserId, ContentHash)` indexes.
- VERIFIED: Reviewed generated migration for expected table and indexes.
- VERIFIED: Guided DTO design for `CreateReceiptRequest`, `ReceiptResponse`, `ReceiptListResponse`, and `ReceiptQueryParameters`.
- VERIFIED: Recommended next controller implementation order: skeleton, current user helper, `GET /receipts`, `GET /receipts/{id}`, `POST /receipts`, then `DELETE /receipts/{id}`.
- VERIFIED: Explained multipart/form-data `.http` request structure for file uploads.
- VERIFIED: Explained `[Required]` vs manual file existence checks.
- VERIFIED: Explained `[RequestSizeLimit]` vs manual file size checks.
- VERIFIED: Explained file stream reading, stream consumption, content hash calculation, and file saving mechanics.
- VERIFIED: Explained cross-resource consistency risk and cleanup pattern when local file save and database save are both involved.
- VERIFIED: Explained `throw;` vs `throw ex;`.
- VERIFIED: Explained pending-only receipt deletion and enum comparison.
- VERIFIED: Identified and explained PNG signature byte issue.
- VERIFIED: Explained and guided explicit `SortBy` switch implementation.

## Work Not Fully Claimable As Independently Designed

- VERIFIED: Codex provided substantial design guidance for receipt status modeling, enum placement, and enum persistence considerations.
- VERIFIED: Codex provided substantial design guidance for `StorageKey`, `ContentHash`, and duplicate-upload strategy.
- VERIFIED: Codex recommended specific EF Core indexes and explained why `OriginalFileName` should not be unique.
- VERIFIED: Codex guided the shape of receipt API DTOs, especially why upload request should only accept `IFormFile`.
- VERIFIED: Codex reviewed the generated migration and confirmed expected schema.
- VERIFIED: Codex provided substantial guidance on `POST /receipts` pipeline design, including validation order, content hashing, storage key generation, local file saving, metadata persistence, and cleanup on failure.
- VERIFIED: Codex provided substantial guidance on `DELETE /receipts/{id}` semantics, pending-only deletion, and best-effort local file cleanup.
- VERIFIED: Codex provided substantial guidance on manual `.http` multipart request construction.
- VERIFIED: Codex generated and later updated this handoff document.
- PARTIAL: Hayden implemented the repository changes interactively, but some design decisions were strongly mentored and should not be represented as entirely independent architecture work.

## Tests, Validation, Security, And Error Handling

- VERIFIED: EF Core migration was generated for the receipt schema.
- VERIFIED: User reported applying the migration to the database.
- VERIFIED: Database-level duplicate prevention exists in schema through unique `(AppUserId, ContentHash)` index.
- VERIFIED: Database-level ownership relationship exists through `AppUserId` foreign key.
- VERIFIED: Database-level required fields and max lengths exist for receipt metadata.
- PARTIAL: Exact 64-character hash validation is not enforced by a database check constraint.
- VERIFIED: Upload file existence validation is implemented.
- VERIFIED: Upload file size validation is implemented.
- VERIFIED: Upload file extension validation is implemented.
- VERIFIED: Upload MIME type validation is implemented.
- VERIFIED: Basic corrupted/fake upload rejection is implemented using file signature validation.
- VERIFIED: Original filename is sanitized with `Path.GetFileName(...)` before metadata persistence.
- VERIFIED: Server-owned storage key generation is implemented.
- VERIFIED: SHA-256 content hash calculation from uploaded file stream is implemented.
- VERIFIED: Deletion is restricted to `Pending` receipts.
- VERIFIED: Upload attempts with duplicate file content for the same user return conflict when detected by pre-check.
- VERIFIED: Local file cleanup is attempted if database save fails after file write.
- VERIFIED: Local file cleanup is attempted after successful database metadata deletion.
- PLANNED: Add virus-scan placeholder later.
- VERIFIED: `dotnet build --no-restore` passed after receipt controller implementation.
- VERIFIED: Manual testing was reported successful for Milestone 4 receipt upload/list/get/delete behavior.
- VERIFIED: No automated tests for Milestone 4 receipt behavior exist yet.

## Refactors And Why They Happened

- VERIFIED: Receipt folder was corrected from singular `Models/Receipt` to plural `Models/Receipts`.
  - Reason: Match namespace and existing module folder convention.
- VERIFIED: Receipt creation request was refactored from metadata-heavy request to file-only request.
  - Reason: Metadata should be derived and validated by the server.
- VERIFIED: Receipt query status was refactored from non-nullable enum to nullable enum.
  - Reason: Missing query status should mean "no filter," not enum value `0`.
- VERIFIED: Receipt storage key max length was increased from 320 to 1024.
  - Reason: Object-storage keys can be longer than original filenames.
- VERIFIED: Content type max length was increased from 50 to 100.
  - Reason: MIME types can be longer than short common examples.
- VERIFIED: Unique filename index was replaced by a unique content-hash index scoped by user.
  - Reason: Filename is not reliable identity; file content hash is a stronger duplicate signal.
- VERIFIED: Receipt controller filename/class was aligned to plural `ReceiptsController`.
  - Reason: Match route `/receipts` and existing plural controller naming style.
- VERIFIED: Receipt query sorting was refactored from direction-only created-date sorting to explicit sort-key handling.
  - Reason: Make `SortBy` query parameter behavior match the API contract.
- VERIFIED: Receipt delete was refactored from metadata-only deletion to DB deletion plus best-effort local file cleanup.
  - Reason: Avoid leaving uploaded receipt files behind when users delete pending receipts.
- VERIFIED: Receipt create was refactored to wrap local file save plus metadata save in cleanup logic.
  - Reason: Avoid orphaned local files if database persistence fails after file write.

## Remaining Technical Debt And Unfinished Work

- VERIFIED: No receipt service/storage abstraction exists yet.
- PLANNED: Object storage abstraction is expected in Milestone 5.
- VERIFIED: `ReceiptStatus.Deleted` exists, but the Milestone 4 controller uses hard delete rather than soft delete.
- PARTIAL: Cascade delete from `AppUser` to receipts removes receipt metadata but does not address physical file cleanup for user deletion.
- PARTIAL: `ContentHash` length is max-limited in database but not exact-length constrained.
- PARTIAL: No automated tests exist for receipt schema, duplicate constraints, ownership, or upload validation.
- PARTIAL: Current controllers duplicate current-user claim parsing; possible future refactor to shared current-user service.
- PARTIAL: Local upload root is hardcoded via `Directory.GetCurrentDirectory()` and `uploaded-receipts`; configuration-based local root is deferred.
- PARTIAL: File signature validation only checks leading bytes and does not fully parse/validate image or PDF structure.
- PARTIAL: File deletion after database delete is best-effort and logs failures; no reconciliation/background cleanup job exists.
- PARTIAL: If the database unique constraint catches a race condition after the pre-check, the current global exception handling path may return a generic server error instead of a polished `409 Conflict`.
- PARTIAL: No virus scanning is implemented.
- PARTIAL: No download endpoint or signed URL behavior exists; this is deferred to storage/object-access work.

## Evidence Files

- `README.md`
- `documents/milestone_4_note.md`
- `documents/milestone_4_handoff.md`
- `expense_management_app/Models/Receipts/Receipt.cs`
- `expense_management_app/Models/Receipts/ReceiptStatus.cs`
- `expense_management_app/Models/Identity/AppUser.cs`
- `expense_management_app/Infrastructure/Persistence/AppDbContext.cs`
- `expense_management_app/Migrations/20260814002125_AddReceiptUploadModule.cs`
- `expense_management_app/Migrations/20260814002125_AddReceiptUploadModule.Designer.cs`
- `expense_management_app/Migrations/AppDbContextModelSnapshot.cs`
- `expense_management_app/Controllers/ReceiptsController.cs`
- `expense_management_app/Contracts/Receipts/Requests/CreateReceiptRequest.cs`
- `expense_management_app/Contracts/Receipts/Responses/ReceiptResponse.cs`
- `expense_management_app/Contracts/Receipts/Responses/ReceiptListResponse.cs`
- `expense_management_app/Contracts/Receipts/ReceiptQueryParameters.cs`

## Relevant Migration Evidence

- VERIFIED: `20260814002125_AddReceiptUploadModule.cs` creates table `Receipts`.
- VERIFIED: `Receipts.AppUserId` is a non-null foreign key to `AppUsers.Id`.
- VERIFIED: `Receipts.Status` is stored as integer.
- VERIFIED: `Receipts.FileSize` is stored as bigint.
- VERIFIED: `Receipts.CreatedAt` and `Receipts.UpdatedAt` are stored as `timestamp with time zone`.
- VERIFIED: `IX_Receipts_AppUserId_ContentHash` is unique.
- VERIFIED: `IX_Receipts_AppUserId_CreatedAt` exists.
- VERIFIED: `IX_Receipts_AppUserId_Status` exists.

## Verification Commands And Results

- VERIFIED: Migration file was inspected after generation.
- VERIFIED: `git status --short` shows Milestone 4 receipt files as untracked/modified at handoff time.
- VERIFIED: User reported running `dotnet ef database update --project expense_management_app`.
- UNVERIFIED: Database update result was not independently checked through a database query in this audit pass.
- VERIFIED: `dotnet build expense_management_app\expense_management_app.csproj --no-restore` passed after receipt controller changes.
- VERIFIED: User reported successful manual testing of the Milestone 4 receipt workflows.
- VERIFIED: Manual testing confirmation included that tests "are successed, all are confirmed and run smoothly."
- UNVERIFIED: No automated tests were run for Milestone 4 during this handoff creation.

## Exclusions

- VERIFIED: Object storage abstraction is deferred to Milestone 5.
- VERIFIED: Background processing, OCR, AI parsing, review flow, budgeting, analytics, notifications, and production deployment are outside the current completed Milestone 4 work.
