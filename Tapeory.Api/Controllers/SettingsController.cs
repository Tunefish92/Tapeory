using Tapeory.Api.Settings;
using Microsoft.AspNetCore.Mvc;
using Tapeory.Api.Data.Entities;

namespace Tapeory.Api.Controllers;

[ApiController]
[Route("api/settings")]
public sealed class SettingsController(AppSettingsService settings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await settings.GetAsync(cancellationToken));

    /// <summary>Partial update — omitted (null) properties keep their current value.</summary>
    [HttpPut]
    public async Task<IActionResult> Update(UpdateAppSettingsRequest request, CancellationToken cancellationToken)
    {
        // The other settings are preferences; this one decides who gets in.
        if (request.GuestPrinting is not null && !User.IsInRole(nameof(UserRole.Admin)))
        {
            return Problem("Only administrators can do this.", statusCode: StatusCodes.Status403Forbidden);
        }

        var errors = AppSettingsService.Validate(request);

        if (errors.Count > 0)
        {
            return ValidationProblem(new ValidationProblemDetails(errors));
        }

        return Ok(await settings.UpdateAsync(request, cancellationToken));
    }
}
