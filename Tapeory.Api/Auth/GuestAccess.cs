using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Tapeory.Api.Settings;

namespace Tapeory.Api.Auth;

/// <summary>
/// Opens an endpoint to guests, people who aren't signed in, while an administrator allows them
/// to design and print labels. Without it, an endpoint needs an account as soon as one exists.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowGuestsAttribute : Attribute;

/// <summary>
/// Guests: they see, copy and print public templates, make new ones, and in the same browser change
/// the templates they made and follow the jobs they printed. A signed cookie for each remembers those.
/// Their requests carry a principal that says so, because one without an account otherwise means
/// that Tapeory has no accounts yet and is open to everyone.
/// </summary>
public static class GuestAccess
{
    public const string JobsCookieName = "tapeory.guest-jobs";

    /// <summary>What the print history shows as the author of a guest's job.</summary>
    public const string AuthorName = "Guest";

    private const string GuestClaim = "tapeory:guest";

    /// <summary>Something a guest made: the last <paramref name="Max"/> ids are kept in a cookie, for
    /// <paramref name="For"/> after the latest one.</summary>
    private sealed record Memory(string Cookie, string Claim, string Purpose, int Max, TimeSpan For);

    private static readonly Memory Jobs = new(JobsCookieName, "tapeory:guest-job", "Tapeory.GuestJobs", 20, TimeSpan.FromDays(1));
    private static readonly Memory Templates =
        new("tapeory.guest-templates", "tapeory:guest-template", "Tapeory.GuestTemplates", 100, TimeSpan.FromDays(30));

    // Only until the image is saved in a template, which then shows it.
    private static readonly Memory Images =
        new("tapeory.guest-images", "tapeory:guest-image", "Tapeory.GuestImages", 50, TimeSpan.FromDays(1));

    public static bool IsGuest(ClaimsPrincipal user) => user.HasClaim(claim => claim.Type == GuestClaim);

    /// <summary>The jobs this guest printed, from the cookie of their browser.</summary>
    public static List<int> JobIds(ClaimsPrincipal user) => Ids(user, Jobs);

    /// <summary>The templates this guest made.</summary>
    public static List<int> TemplateIds(ClaimsPrincipal user) => Ids(user, Templates);

    /// <summary>The images this guest uploaded.</summary>
    public static List<int> ImageIds(ClaimsPrincipal user) => Ids(user, Images);

    private static List<int> Ids(ClaimsPrincipal user, Memory memory) =>
        [.. user.FindAll(memory.Claim).Select(claim => int.Parse(claim.Value, CultureInfo.InvariantCulture))];

    /// <summary>Whether this request, without a valid session, may use the endpoint as a guest.</summary>
    public static async Task<bool> IsAllowedAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<AllowGuestsAttribute>() is null)
        {
            return false;
        }

        if (HasSessionCookie(context))
        {
            // The session ended. Going on as a guest would hide that from the web UI, so this
            // request is refused, and the next one comes without the cookie.
            await context.SignOutAsync(AuthSetup.Scheme);
            return false;
        }

        return await context.RequestServices.GetRequiredService<AppSettingsService>().IsGuestPrintingAllowedAsync(cancellationToken);
    }

    public static bool HasSessionCookie(HttpContext context) => context.Request.Cookies.ContainsKey(AuthSetup.CookieName);

    /// <summary>
    /// Marks every request without a session as a guest's once accounts exist. Goes after the
    /// authorization, which sets the user; that decides whether a guest gets in at all.
    /// </summary>
    public static IApplicationBuilder UseGuests(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated != true
                && context.GetEndpoint() is { } endpoint
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && await context.RequestServices.GetRequiredService<UserDirectory>().HasUsersAsync(context.RequestAborted))
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(GuestClaim, "true"), .. Read(context, Jobs), .. Read(context, Templates), .. Read(context, Images)]));
            }

            await next(context);
        });

    /// <summary>Lets a guest follow, stop and reprint the job they just created. Does nothing for
    /// an account, which sees its own jobs anyway; the same goes for the other two.</summary>
    public static void RememberJob(HttpContext context, int jobId) => Remember(context, Jobs, jobId);

    /// <summary>Lets a guest go on changing the template they just made or saved.</summary>
    public static void RememberTemplate(HttpContext context, int templateId) => Remember(context, Templates, templateId);

    /// <summary>Lets a guest see and use the image they just uploaded.</summary>
    public static void RememberImage(HttpContext context, int fileId) => Remember(context, Images, fileId);

    private static void Remember(HttpContext context, Memory memory, int id)
    {
        if (!IsGuest(context.User))
        {
            return;
        }

        if (!Ids(context.User, memory).Contains(id))
        {
            ((ClaimsIdentity)context.User.Identity!).AddClaim(ClaimFor(memory, id));
        }

        context.Response.Cookies.Append(
            memory.Cookie,
            Protector(context, memory).Protect(string.Join(',', Ids(context.User, memory).TakeLast(memory.Max)), memory.For),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = context.Request.IsHttps,
                IsEssential = true,
                MaxAge = memory.For
            });
    }

    private static Claim ClaimFor(Memory memory, int id) => new(memory.Claim, id.ToString(CultureInfo.InvariantCulture));

    private static IEnumerable<Claim> Read(HttpContext context, Memory memory)
    {
        if (context.Request.Cookies[memory.Cookie] is not { Length: > 0 } cookie)
        {
            return [];
        }

        try
        {
            return [.. Protector(context, memory).Unprotect(cookie).Split(',')
                .Select(id => ClaimFor(memory, int.Parse(id, CultureInfo.InvariantCulture)))];
        }
        catch (CryptographicException)
        {
            // Expired, or signed with keys this server no longer has.
            return [];
        }
    }

    private static ITimeLimitedDataProtector Protector(HttpContext context, Memory memory) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(memory.Purpose).ToTimeLimitedDataProtector();
}
