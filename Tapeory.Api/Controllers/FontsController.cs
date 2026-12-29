using Tapeory.Api.Auth;
using Tapeory.Api.Rendering;
using Microsoft.AspNetCore.Mvc;

namespace Tapeory.Api.Controllers;

[ApiController]
[Route("api/fonts")]
public sealed class FontsController(FontCatalog fonts) : ControllerBase
{
    /// <summary>The weight of the letters in the file, which isn't always the one asked for.</summary>
    public const string WeightHeader = "X-Font-Weight";

    /// <summary>Font families installed on the server that labels can be rendered with.</summary>
    [HttpGet]
    [AllowGuests]
    public IActionResult List() => Ok(fonts.Families);

    /// <summary>
    /// The font file itself, so the browser editor previews with exactly the font the printed
    /// label uses. Only families from <see cref="List"/> are served.
    /// </summary>
    [HttpGet("file")]
    [AllowGuests]
    public IActionResult GetFile([FromQuery] string family, [FromQuery] string? weight)
    {
        if (fonts.Find(family) is null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Font not installed.");
        }

        var file = fonts.GetFontFile(family, IsBold(weight));
        if (file is null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Font file unavailable.");
        }

        // Installed fonts change rarely; a day of browser caching keeps the editor snappy.
        Response.Headers.CacheControl = "private, max-age=86400";
        Response.Headers[WeightHeader] = file.Bold ? "700" : "400";
        return File(file.Data, file.ContentType);
    }

    /// <summary>
    /// The fonts that stand in for characters of <see cref="SubstitutesRequest.Text"/> the family
    /// lacks; for a family that isn't installed, that is all of them. The renderer draws the same
    /// characters with the same fonts, so an editor that loads them shows what will print. A POST because the text on a label doesn't belong in a URL.
    /// </summary>
    [HttpPost("substitutes")]
    [AllowGuests]
    public IActionResult Substitutes([FromBody] SubstitutesRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Family))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "A font family is required.");
        }

        using var font = new LabelFont(fonts.Find(request.Family) ?? request.Family, IsBold(request.Weight));
        var (substitutes, missing) = font.Check(request.Text ?? string.Empty);

        return Ok(new SubstitutesResponse(
            [.. substitutes.Select(substitute => new SubstituteResponse(substitute.Key.Id, substitute.Value, substitute.Key.File.Bold))],
            missing));
    }

    /// <summary>The font file of a substitute, by the id <see cref="Substitutes"/> gave it.</summary>
    [HttpGet("substitutes/{id}")]
    [AllowGuests]
    public IActionResult GetSubstitute(string id)
    {
        if (SubstituteFonts.Find(id) is not { } substitute)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Font file unavailable.");
        }

        Response.Headers.CacheControl = "private, max-age=86400";
        return File(substitute.File.Data, substitute.File.ContentType);
    }

    private static bool IsBold(string? weight) => string.Equals(weight, "bold", StringComparison.OrdinalIgnoreCase);
}

public sealed record SubstitutesRequest(string? Family, string? Weight, string? Text);

/// <param name="Characters">The characters of the text this font draws.</param>
/// <param name="Bold">Whether it has bold letters; if not, bold text is drawn thickened.</param>
public sealed record SubstituteResponse(string Id, string Characters, bool Bold);

/// <param name="Missing">Characters no installed font has; they print as empty boxes.</param>
public sealed record SubstitutesResponse(IReadOnlyList<SubstituteResponse> Fonts, string Missing);
