using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tapeory.Api.Auth;
using Tapeory.Api.Backups;
using Tapeory.Api.Data;
using Tapeory.Api.Data.Entities;
using Tapeory.Api.Rendering;
using Tapeory.Api.Templates;

namespace Tapeory.Api.Uploads;

/// <summary>Who may see which uploaded image: whoever uploaded it, administrators, and everyone who
/// can see a template it is part of.</summary>
public sealed class ImageAccess(AppDbContext db)
{
    private const int MaxGuestWidthMm = 2000;
    private const int MaxGuestHeightMm = 200;

    public async Task<bool> CanViewAsync(ClaimsPrincipal user, UploadedFile file, CancellationToken cancellationToken)
    {
        var access = TemplateAccess.For(user);
        var uploadedIt = access.IsGuest ? GuestAccess.ImageIds(user).Contains(file.Id) : file.OwnerUserId == access.UserId;

        return access.IsAdmin || uploadedIt || await IsInVisibleTemplateAsync(file.Id, access, cancellationToken);
    }

    /// <summary>
    /// Why a guest can't save this design, or null. What a guest saves is public, so a design naming
    /// an image they can't see themselves would publish it, for example one of a private template. And
    /// drawing a label takes memory by its size, so theirs has to be one that a printer could print.
    /// </summary>
    public async Task<string?> CheckGuestDesignAsync(
        ClaimsPrincipal user, decimal widthMm, decimal heightMm, string editorJson, CancellationToken cancellationToken)
    {
        if (!GuestAccess.IsGuest(user))
        {
            return null;
        }

        if (widthMm > MaxGuestWidthMm || heightMm > MaxGuestHeightMm)
        {
            return $"Without an account, a label can be at most {MaxGuestWidthMm} mm long and {MaxGuestHeightMm} mm high.";
        }

        List<int> ids;

        try
        {
            // What the renderer draws, and what a template counts as containing.
            ids = [.. LabelDocumentParser.Parse(editorJson).Objects.OfType<RenderableImage>().Select(image => image.UploadedFileId)
                .Union(LabelDocumentImages.FindImageFileIds(editorJson))
                .Where(id => id != 0)];
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return "The design can't be read.";
        }

        foreach (var id in ids)
        {
            var file = await db.UploadedFiles.AsNoTracking()
                .SingleOrDefaultAsync(f => f.Id == id && f.Category == FileStorageCategory.Image, cancellationToken);

            if (file is null || !await CanViewAsync(user, file, cancellationToken))
            {
                return "The design contains an image that isn't available. Remove it or upload it again.";
            }
        }

        return null;
    }

    /// <summary>Whether image <paramref name="id"/> is part of a template the viewer can see:
    /// in any of its versions' designs, or as a preview image.</summary>
    private async Task<bool> IsInVisibleTemplateAsync(int id, TemplateAccess access, CancellationToken cancellationToken)
    {
        var versions = access.Visible(db.Templates.Where(template => template.DeletedAt == null))
            .SelectMany(template => template.Versions);

        if (await versions.AnyAsync(version => version.PreviewImageFileId == id, cancellationToken))
        {
            return true;
        }

        // The database narrows it down; parsing the design decides (id 12 isn't id 123).
        var marker = id.ToString(CultureInfo.InvariantCulture);
        var designs = await versions
            .Where(version => version.EditorJson.Contains(marker))
            .Select(version => version.EditorJson)
            .ToListAsync(cancellationToken);

        return designs.Any(design => LabelDocumentImages.FindImageFileIds(design).Contains(id));
    }
}
