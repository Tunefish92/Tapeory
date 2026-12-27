using Tapeory.Api.Auth;
using Tapeory.Api.Data;
using Tapeory.Api.Data.Entities;
using Tapeory.Api.Storage;
using Tapeory.Api.Uploads;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tapeory.Api.Controllers;

[ApiController]
[Route("api/uploads")]
public sealed class UploadsController(AppDbContext db, FileStorageService fileStorage, ImageStore images, ImageAccess access) : ControllerBase
{
    [HttpPost("images")]
    [AllowGuests]
    [RequestSizeLimit(ImageUploadValidator.MaxSizeBytes)]
    public async Task<IActionResult> UploadImage(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return Problem("No file was uploaded.", statusCode: StatusCodes.Status400BadRequest);
        }

        // Checked before reading, so an oversized upload isn't taken into memory first.
        var validation = ImageUploadValidator.Validate(file.ContentType, file.Length);

        if (!validation.IsValid)
        {
            return Problem(validation.Error, statusCode: StatusCodes.Status400BadRequest);
        }

        using var buffer = new MemoryStream();
        await using (var content = file.OpenReadStream())
        {
            await content.CopyToAsync(buffer, cancellationToken);
        }

        var stored = await images.StoreAsync(
            buffer.ToArray(), file.ContentType, file.FileName, AuthClaims.UserId(User), cancellationToken);

        if (stored.File is not { } uploadedFile)
        {
            return Problem(stored.Error, statusCode: StatusCodes.Status400BadRequest);
        }

        GuestAccess.RememberImage(HttpContext, uploadedFile.Id);

        return CreatedAtAction(
            nameof(GetImage),
            new { id = uploadedFile.Id },
            ToResponse(uploadedFile));
    }

    [HttpGet("images/{id:int}")]
    [AllowGuests]
    public async Task<IActionResult> GetImage(int id, CancellationToken cancellationToken)
    {
        var uploadedFile = await db.UploadedFiles
            .SingleOrDefaultAsync(f => f.Id == id && f.Category == FileStorageCategory.Image, cancellationToken);

        if (uploadedFile is null || !await access.CanViewAsync(User, uploadedFile, cancellationToken))
        {
            return NotFound();
        }

        var stream = fileStorage.OpenRead(uploadedFile.RelativePath);
        return File(stream, uploadedFile.ContentType, uploadedFile.OriginalFileName);
    }

    private static UploadedImageResponse ToResponse(UploadedFile file) => new(
        file.Id,
        file.FileName,
        file.OriginalFileName,
        file.ContentType,
        file.SizeBytes,
        $"/api/uploads/images/{file.Id}",
        file.CreatedAt);
}
