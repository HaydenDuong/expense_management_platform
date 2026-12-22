using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using expense_management_app.Contracts.Receipts;
using expense_management_app.Contracts.Receipts.Requests;
using expense_management_app.Contracts.Receipts.Responses;
using expense_management_app.Infrastructure.Persistence;
using expense_management_app.Models.Receipts;
using expense_management_app.Services.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace expense_management_app.Controllers;

[ApiController]
[Authorize]
[Route("receipts")]
public class ReceiptsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<ReceiptsController> _logger;
    private readonly IObjectStorage _objectStorage;

    public ReceiptsController(
        AppDbContext context, 
        ILogger<ReceiptsController> logger,

        // `objectStorage` is the parameter ASP.NET supploes when it creates the controller
        // `_objectStorage` is the field that remembers `objectStorage` so our action methods can use it later.
        // The controller (ReceiptController) holds whatever value pass in as objectStorage as an IObjectStorage.
        // When the controller calls for `UploadAsync`, C# runs that instance's implementation (LocalObjectStorage's implementation - functions written in it)
        IObjectStorage objectStorage)
    {
        _context = context;
        _logger = logger;
        _objectStorage = objectStorage;
    }

    [HttpGet]
    public async Task<ActionResult<ReceiptListResponse>> GetReceipts(
        [FromQuery] ReceiptQueryParameters query)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            _logger.LogWarning("Request rejected because the subject claim was missing or invalid.");
            return Unauthorized();
        }

        var receiptQuery = _context.Receipts
            .Where(receipt => receipt.AppUserId == userId);
        
        if (query.FromCreatedAt is not null)
        {
            receiptQuery = receiptQuery
                .Where(receipt => receipt.CreatedAt >= query.FromCreatedAt);
        }

        if (query.ToCreatedAt is not null)
        {
            receiptQuery = receiptQuery
                .Where(receipt => receipt.CreatedAt <= query.ToCreatedAt);
        }

        if (query.Status is not null)
        {
            receiptQuery = receiptQuery
                .Where(receipt => receipt.Status == query.Status);
        }

        var totalCount = await receiptQuery.CountAsync();

        var sortBy = query.SortBy.Trim().ToLowerInvariant();
        var sortDirection = query.SortDirection.Trim();

        receiptQuery = sortBy switch
        {
            "filesize" => sortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase)
                ? receiptQuery.OrderBy(receipt => receipt.FileSize)
                : receiptQuery.OrderByDescending(receipt => receipt.FileSize),
            
            "status" => sortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase)
                ? receiptQuery.OrderBy(receipt => receipt.Status)
                : receiptQuery.OrderByDescending(receipt => receipt.Status),

            "originalfilename" => sortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase)
                ? receiptQuery.OrderBy(receipt => receipt.OriginalFileName)
                : receiptQuery.OrderByDescending(receipt => receipt.OriginalFileName),

            _ => sortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase)
                ? receiptQuery.OrderBy(receipt => receipt.CreatedAt)
                : receiptQuery.OrderByDescending(receipt => receipt.CreatedAt)
        };
        
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Max(query.Page, 1);
        var skip = (page - 1) * pageSize;

        receiptQuery = receiptQuery
            .Skip(skip)
            .Take(pageSize);
        
        var items = await receiptQuery
            .Select(receipt => new ReceiptResponse
            {
                Id = receipt.Id,
                Status = receipt.Status,
                OriginalFileName = receipt.OriginalFileName,
                ContentType = receipt.ContentType,
                FileSize = receipt.FileSize,
                CreatedAt = receipt.CreatedAt,
                UpdatedAt = receipt.UpdatedAt
            })
            .ToListAsync();
        
        var response = new ReceiptListResponse
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return Ok(response);
    }

    [HttpGet("{receiptId}")]
    public async Task<ActionResult<ReceiptResponse>> GetOneReceipt(
        [FromRoute] int receiptId)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            _logger.LogWarning("Request rejected because the subject claim is missing or invalid.");
            return Unauthorized();
        }

        var response = await _context.Receipts
            .Where(receipt =>
                receipt.AppUserId == userId &&
                receipt.Id == receiptId)
            .Select(receipt => new ReceiptResponse
            {
                Id = receipt.Id,
                Status = receipt.Status,
                OriginalFileName = receipt.OriginalFileName,
                ContentType = receipt.ContentType,
                FileSize = receipt.FileSize,
                CreatedAt = receipt.CreatedAt,
                UpdatedAt = receipt.UpdatedAt
            })
            .FirstOrDefaultAsync();
        
        if (response is null)
        {
            _logger.LogWarning("Request rejected because this receipt is not exist or invalid.");
            return NotFound();
        }

        return Ok(response);
    }
    
    [HttpGet("{receiptId}/download")]
    public async Task<ActionResult> DownloadReceipt(
        [FromRoute] int receiptId)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            _logger.LogWarning("Request rejected because the subject claim is missing or invalid.");
            return Unauthorized();
        }

        var receipt = await _context.Receipts
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == receiptId && r.AppUserId == userId);
        
        if (receipt is null)
        {
            _logger.LogWarning("Cannot retrieved this receipt {ReceiptId}", receiptId);
            return NotFound();
        }

        Stream stream;

        try
        {
            stream = await _objectStorage.DownloadAsync(
                receipt.StorageKey,
                HttpContext.RequestAborted
            );
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _logger.LogWarning(ex, "Stored file is missing for receipt {ReceiptId}.", receiptId);
            return NotFound();
        }

        // `File()` method is inherited from `: ControllerBase`
        // `NotFound()`, `Unauthorized()` are the inherited methods as well from `: ControllerBase`
        // `ControllerBase.File(...)` has several overloads - this means the same method name can accept different argument lists.
        // The following code line: sends the bytes and sets the content type, and suggests a filename (receipt.OriginalFileName)
        // We can pass in just File(stream, receipt.ContentType) as well
        return File(stream, receipt.ContentType, receipt.OriginalFileName);
    }

    [HttpPost]
    [RequestSizeLimit(10 * 1024 * 1024)] // protects the HTTP request pipeline
    public async Task<ActionResult<ReceiptResponse>> CreateReceipt(

        // [FromForm] is used because file uploads usually come as: multipart/form-data
        // Not JSON - the request body is not:
        // {
        //      "file": "..."
        // }
        // Rather: 
        // Form field named "file" containing binary file bytes
        [FromForm] CreateReceiptRequest request)
    {
        // UserId Validity Check
        if (!TryGetCurrentUserId(out var userId))
        {
            _logger.LogWarning("Request rejected because the subject claim is missing or invalid");
            return Unauthorized();
        }

        // Validate File Exists
        // Eventhough [Required] is declared in "CreateReceiptRequest.cs" for IFormFile "File"
        // Upload validation is important & need to be added again & explicit
        if (request.File is null || request.File.Length == 0)
        {
            _logger.LogWarning("Request rejected because the upload file is missing or invalid.");
            return BadRequest();
        }

        // Validate File Size
        // Manual request.File.Length check == protects this app business rule
        const long maxFileSize = 10 * 1024 * 1024;
        if (request.File.Length > maxFileSize)
        {
            _logger.LogWarning("Request rejected because the upload file is over 10 MB.");
            return BadRequest();
        }

        // Validate Extension
        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".pdf" };
        var extension = Path.GetExtension(request.File.FileName).ToLowerInvariant();
        
        if (!allowedExtensions.Contains(extension))
        {
            _logger.LogWarning("Request rejected because the upload file extension is not supported.");
            return BadRequest();
        }

        // Validate MIME (Content) Type
        // Note: MIME type from the request can be spoofed => this is not full security.
        // Later: corrupted-file / header validation will improving this
        var allowedContentType = new[]
        {
            "image/jpg",
            "image/jpeg",
            "image/png",
            "application/pdf"
        };

        if (!allowedContentType.Contains(request.File.ContentType))
        {
            _logger.LogWarning("Request rejected because the upload file content type is not supported.");
            return BadRequest();
        }

        // File - Corruption Check
        // Currently, this only support obvious fake / corrupted files
        // Does not fully prove the entire file is valid like: A PDF might start with valid headerBytes %PDF but broken halfway through
        if (!HasValidFileSignature(request.File, extension))
        {
            _logger.LogWarning("Request rejected because the upload file signature is invalid.");
            return BadRequest();
        }

        // Generate Storage Key
        // Note: Do not trust the original filename for storage
        // Generate a standard name => Avoids collisions and weird user filenames becoming storage paths.
        var now = DateTime.UtcNow;
        var storageKey = $"receipts/{userId}/{now:yyyy/MM}/{Guid.NewGuid()}{extension}";    // receipts/7/2026/08/0f8fad5b-d9cb-469f-a165-70867728950e.pdf

        // Calculate Content Hash
        await using var stream = request.File.OpenReadStream();
        using var sha256 = SHA256.Create();
        var hashBytes = await sha256.ComputeHashAsync(stream);
        var contentHash = Convert.ToHexString(hashBytes).ToLowerInvariant();

        // Check Duplicate ContentHash for this current UserId before saving
        // Avoid same file upload twice
        var duplicateExists = await _context.Receipts
            .AnyAsync(receipt =>
                receipt.AppUserId == userId &&
                receipt.ContentHash == contentHash);
        
        if (duplicateExists)
        {
            _logger.LogWarning("Request rejected because this file is already exist.");
            return Conflict();
        }

        // Save this file
        var receipt = new Receipt
        {
            AppUserId = userId,
            Status = ReceiptStatus.Pending,
            OriginalFileName = Path.GetFileName(request.File.FileName),
            StorageKey = storageKey,
            ContentType = request.File.ContentType,
            ContentHash = contentHash,
            FileSize = request.File.Length,
            CreatedAt = now,
            UpdatedAt = now
        };

        // Open a fresh stream because the hashing step read the earlier one.
        await using (var uploadStream = request.File.OpenReadStream())
        {
            await _objectStorage.UploadAsync(
                storageKey,
                uploadStream,
                receipt.ContentType
            );
        }

        // Reaching here means the upload succeeded
        try
        {
            _context.Receipts.Add(receipt);
            await _context.SaveChangesAsync();
        }
        catch
        {
            try
            {
                await _objectStorage.DeleteAsync(storageKey);
            }
            catch (Exception cleanupException)
            {
                _logger.LogError(
                    cleanupException,
                    "Failed to remove uploaded receipt {StorageKey} after the database save failed.",
                    storageKey
                );
            }

            throw;
        }

        // Log reports successful UploadAsync()
        _logger.LogInformation("Receipt {ReceiptId} was saved.", receipt.Id);

        var response = new ReceiptResponse
        {
            Id = receipt.Id,
            Status = receipt.Status,
            OriginalFileName = receipt.OriginalFileName,
            ContentType = receipt.ContentType,
            FileSize = receipt.FileSize,
            CreatedAt = receipt.CreatedAt,
            UpdatedAt = receipt.UpdatedAt
        };

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpDelete("{receiptId}")]
    public async Task<ActionResult> DeleteReceipt(
        [FromRoute] int receiptId)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            _logger.LogWarning("Request rejected because the subject claim is missing or invalid.");
            return Unauthorized();
        }

        var receipt = await _context.Receipts
            .FirstOrDefaultAsync(receipt =>
                receipt.AppUserId == userId &&
                receipt.Id == receiptId);
        
        if (receipt is null)
        {
            _logger.LogWarning("Request rejected because this Receipt ID does not exist or invalid.");
            return NotFound();
        }

        if (receipt.Status != ReceiptStatus.Pending)
        {
            _logger.LogWarning("Request rejected because this receipt is processing now.");
            return Conflict();
        }

        _context.Receipts.Remove(receipt);
        await _context.SaveChangesAsync();
        _logger.LogInformation("Delete request for this receipt is successed.");

        try
        {
            await _objectStorage.DeleteAsync(receipt.StorageKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex, 
                "Receipt {ReceiptId} was removed from the database, but deleting storage object {StorageKey} failed.", 
                receipt.Id,
                receipt.StorageKey);
        }
        
        return NoContent();
    }

    private bool TryGetCurrentUserId(out int userId)
    {
        var userIdValue = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(userIdValue, out userId);
    }

    private static bool HasValidFileSignature(IFormFile file, string extension)
    {
        var signature = new Dictionary<string, byte[]>
        {
            [".pdf"] = [0x25, 0x50, 0x44, 0x46],
            [".png"] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            [".jpg"] = [0xFF, 0xD8, 0xFF],
            [".jpeg"] = [0xFF, 0xD8, 0xFF] 
        };

        if (!signature.TryGetValue(extension, out var expectedSignature))
        {
            return false;
        }

        if (file.Length < expectedSignature.Length)
        {
            return false;
        }

        var headerBytes = new byte[expectedSignature.Length];
        using var stream = file.OpenReadStream();
        var bytesRead = stream.Read(headerBytes, 0, headerBytes.Length);

        return bytesRead == expectedSignature.Length &&
            headerBytes.SequenceEqual(expectedSignature);
    }
}
