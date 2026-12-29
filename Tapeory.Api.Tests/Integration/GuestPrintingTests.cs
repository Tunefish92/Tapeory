using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tapeory.Api.Auth;
using Tapeory.Api.Data;
using Tapeory.Api.Data.Entities;
using Tapeory.Api.PrintJobs;
using Tapeory.Api.Printers;
using Tapeory.Api.Settings;
using Tapeory.Api.Templates;

namespace Tapeory.Api.Tests.Integration;

/// <summary>
/// Designing and printing labels without signing in. Like <see cref="AuthTests"/>, each test removes
/// its accounts (and the setting) again: the other tests expect Tapeory to be open.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class GuestPrintingTests(TapeoryWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => CleanUpAsync();

    public Task DisposeAsync() => CleanUpAsync();

    private async Task CleanUpAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Users.ExecuteDeleteAsync();
        await db.ApplicationSettings.Where(s => s.Key == AppSettingsService.GuestPrintingKey).ExecuteDeleteAsync();
        factory.Services.GetRequiredService<UserDirectory>().Reset();
    }

    private HttpClient NewClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(AuthSetup.CsrfHeader, "Tapeory");
        return client;
    }

    private async Task<HttpClient> AdminAsync(bool allowGuests = true)
    {
        var admin = NewClient();
        var response = await admin.PostAsJsonAsync(
            "/api/auth/first-user", new FirstUserRequest($"admin-{Guid.NewGuid():N}"[..20], "The Admin", "correct horse battery"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        if (allowGuests)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/settings", new { guestPrinting = true })).StatusCode);
        }

        return admin;
    }

    private static async Task<TemplateDetailResponse> TemplateAsync(HttpClient client, bool isPublic)
    {
        var response = await client.PostAsJsonAsync(
            "/api/templates",
            new CreateTemplateRequest(
                $"Guest-{Guid.NewGuid():N}", null, null, null, 40m, 20m,
                """{"formatVersion":1,"widthMm":40,"heightMm":20,"objects":[]}""", null),
            JsonOptions);
        var template = (await response.Content.ReadFromJsonAsync<TemplateDetailResponse>(JsonOptions))!;

        if (isPublic)
        {
            Assert.Equal(
                HttpStatusCode.OK,
                (await client.PutAsJsonAsync($"/api/templates/{template.Id}/visibility", new { isPublic = true })).StatusCode);
        }

        return template;
    }

    private static Task<HttpResponseMessage> PrintAsync(HttpClient client, int templateId) =>
        client.PostAsJsonAsync(
            "/api/print-jobs", new CreatePrintJobRequest(templateId, null, null, [new PrintJobItemRequest([], 1)]), JsonOptions);

    private static async Task<PrintJobResponse> PrintedAsync(HttpClient client, int templateId)
    {
        var response = await PrintAsync(client, templateId);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PrintJobResponse>(JsonOptions))!;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string url) => (await client.GetAsync(url)).StatusCode;

    [Fact]
    public async Task IsOffByDefault()
    {
        var admin = await AdminAsync(allowGuests: false);
        var template = await TemplateAsync(admin, isPublic: true);
        var guest = NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(guest, "/api/templates"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PrintAsync(guest, template.Id)).StatusCode);
        Assert.False((await guest.GetFromJsonAsync<AuthStateResponse>("/api/auth/state", JsonOptions))!.GuestPrinting);
    }

    [Fact]
    public async Task Guest_SeesAndPrintsPublicTemplates_ButNotPrivateOnes()
    {
        var admin = await AdminAsync();
        var shared = await TemplateAsync(admin, isPublic: true);
        var secret = await TemplateAsync(admin, isPublic: false);
        var guest = NewClient();

        Assert.True((await guest.GetFromJsonAsync<AuthStateResponse>("/api/auth/state", JsonOptions))!.GuestPrinting);

        var listed = (await guest.GetFromJsonAsync<List<TemplateSummaryResponse>>("/api/templates", JsonOptions))!;
        var mine = Assert.Single(listed, template => template.Id == shared.Id);
        Assert.DoesNotContain(listed, template => template.Id == secret.Id);
        Assert.All(listed, template => Assert.True(template.IsPublic));
        Assert.False(mine.CanEdit);
        Assert.Null(mine.OwnerName);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(guest, $"/api/templates/{shared.Id}"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(guest, $"/api/templates/{shared.Id}/thumbnail"));
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync($"/api/templates/{shared.Id}/preview", new { })).StatusCode);
        Assert.Equal("Guest", (await PrintedAsync(guest, shared.Id)).PrintedBy);

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/templates/{secret.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/templates/{secret.Id}/thumbnail"));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync($"/api/templates/{secret.Id}/preview", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PrintAsync(guest, secret.Id)).StatusCode);
    }

    [Fact]
    public async Task Guest_DoesntSeeAPrivateTemplateWithoutAnOwner()
    {
        var admin = await AdminAsync();
        var orphan = await TemplateAsync(admin, isPublic: false);

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Templates
                .Where(template => template.Id == orphan.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(template => template.OwnerUserId, (int?)null));
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(NewClient(), $"/api/templates/{orphan.Id}"));
    }

    [Fact]
    public async Task Guest_FollowsOnlyTheirOwnJobs()
    {
        var beforeAccounts = NewClient();
        var old = await PrintedAsync(beforeAccounts, (await TemplateAsync(beforeAccounts, isPublic: false)).Id);

        var admin = await AdminAsync();
        var template = await TemplateAsync(admin, isPublic: true);
        var adminJob = await PrintedAsync(admin, template.Id);
        var guest = NewClient();
        var first = await PrintedAsync(guest, template.Id);
        var second = await PrintedAsync(guest, template.Id);
        var otherGuest = NewClient();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(guest, $"/api/print-jobs/{first.Id}"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(guest, $"/api/print-jobs/{second.Id}"));
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsync($"/api/print-jobs/{second.Id}/cancel", null)).StatusCode);

        foreach (var id in new[] { old.Id, adminJob.Id })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/print-jobs/{id}"));
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(otherGuest, $"/api/print-jobs/{first.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await otherGuest.PostAsync($"/api/print-jobs/{first.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherGuest.PostAsync($"/api/print-jobs/{first.Id}/reprint-unprinted", null)).StatusCode);

        // A made-up cookie doesn't help.
        var forger = factory.CreateDefaultClient();
        forger.DefaultRequestHeaders.Add("Cookie", $"{GuestAccess.JobsCookieName}={first.Id}");
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(forger, $"/api/print-jobs/{first.Id}"));

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(admin, $"/api/print-jobs/{first.Id}"));
    }

    [Fact]
    public async Task Guest_SeesPrintersWithoutTheirAddresses()
    {
        var admin = await AdminAsync();
        var created = await admin.PostAsJsonAsync(
            "/api/printers",
            new CreatePrinterRequest($"Guest-{Guid.NewGuid():N}", "PT-P750W", "IpAddress", "192.0.2.7", 9100, null, null, null, null, true));
        var printer = (await created.Content.ReadFromJsonAsync<PrinterResponse>(JsonOptions))!;

        try
        {
            var seen = (await NewClient().GetFromJsonAsync<List<PrinterResponse>>("/api/printers", JsonOptions))!.Single(p => p.Id == printer.Id);

            Assert.Equal(printer.Name, seen.Name);
            Assert.Equal(printer.CutModes, seen.CutModes);
            Assert.Null(seen.Address);
            Assert.Equal("192.0.2.7", (await admin.GetFromJsonAsync<PrinterResponse>($"/api/printers/{printer.Id}", JsonOptions))!.Address);
        }
        finally
        {
            await admin.DeleteAsync($"/api/printers/{printer.Id}");
        }
    }

    private static CreateTemplateVersionRequest Design(params int[] imageIds) => new(
        40m, 20m,
        JsonSerializer.Serialize(new
        {
            formatVersion = 1, widthMm = 40, heightMm = 20,
            objects = imageIds.Select(id => new { type = "image", id = "i", x = 0, y = 0, width = 5, height = 5, uploadedFileId = id, url = "" })
        }),
        null);

    private static async Task<int> UploadAsync(HttpClient client)
    {
        using var bitmap = new SkiaSharp.SKBitmap(4, 4);
        var file = new ByteArrayContent(bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray());
        file.Headers.ContentType = new("image/png");
        var response = await client.PostAsync("/api/uploads/images", new MultipartFormDataContent { { file, "file", "logo.png" } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Guest_ChangesOnlyTheTemplatesTheyMade()
    {
        var admin = await AdminAsync();
        var shared = await TemplateAsync(admin, isPublic: true);
        var guest = NewClient();
        var otherGuest = NewClient();

        var made = await TemplateAsync(guest, isPublic: false);
        Assert.True(made.CanEdit);
        Assert.True(made.IsPublic);

        var copied = await guest.PostAsJsonAsync($"/api/templates/{shared.Id}/duplicate", new { name = "A guest's copy" });
        Assert.Equal(HttpStatusCode.Created, copied.StatusCode);
        var copy = (await copied.Content.ReadFromJsonAsync<TemplateSummaryResponse>(JsonOptions))!;
        Assert.True(copy.CanEdit);

        foreach (var id in new[] { made.Id, copy.Id })
        {
            Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync($"/api/templates/{id}/versions", Design(), JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await guest.PutAsJsonAsync($"/api/templates/{id}", new { name = "Renamed" })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(
            $"/api/templates/{made.Id}/versions", Design() with { WidthMm = 100_000m }, JsonOptions)).StatusCode);

        // Someone else's: the admin's for a guest, a guest's for another guest.
        foreach (var (client, id) in new[] { (guest, shared.Id), (otherGuest, made.Id) })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, $"/api/templates/{id}"));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/templates/{id}/versions", Design(), JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/templates/{id}", new { name = "Mine now" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/templates/{id}")).StatusCode);
        }

        // Once an administrator makes it theirs, the guest is out.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/templates/{copy.Id}/visibility", new { isPublic = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/templates/{copy.Id}"));
        await admin.PutAsJsonAsync($"/api/templates/{copy.Id}/visibility", new { isPublic = true });
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.DeleteAsync($"/api/templates/{copy.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await guest.DeleteAsync($"/api/templates/{made.Id}")).StatusCode);
    }

    [Fact]
    public async Task Guest_UsesTheirOwnImages_ButGetsNoneFromPrivateTemplates()
    {
        // From before accounts, so without an owner, and then in a template made private.
        var beforeAccounts = NewClient();
        var secret = await UploadAsync(beforeAccounts);
        var hidden = await TemplateAsync(beforeAccounts, isPublic: false);
        await beforeAccounts.PostAsJsonAsync($"/api/templates/{hidden.Id}/versions", Design(secret), JsonOptions);
        var admin = await AdminAsync();
        await admin.PutAsJsonAsync($"/api/templates/{hidden.Id}/visibility", new { isPublic = false });

        var guest = NewClient();
        var otherGuest = NewClient();
        var own = await UploadAsync(guest);
        var made = await TemplateAsync(guest, isPublic: false);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(guest, $"/api/uploads/images/{own}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(otherGuest, $"/api/uploads/images/{own}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/uploads/images/{secret}"));

        // Naming the image in a design of their own doesn't get it out either, nor one uploaded later.
        foreach (var id in new[] { secret, own + 1000 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync($"/api/templates/{made.Id}/versions", Design(own, id), JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(
                "/api/templates", new CreateTemplateRequest("Peek", null, null, null, 40m, 20m, Design(id).EditorJson, null), JsonOptions)).StatusCode);
        }

        // Named twice, readers may disagree on which one counts.
        var twice = Design(own).EditorJson.Replace("\"uploadedFileId\":", $"\"uploadedFileId\":{secret},\"uploadedFileId\":");
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(
            $"/api/templates/{made.Id}/versions", new CreateTemplateVersionRequest(40m, 20m, twice, null), JsonOptions)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(guest, $"/api/uploads/images/{secret}"));

        // In a saved template, everyone sees it.
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync($"/api/templates/{made.Id}/versions", Design(own), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(otherGuest, $"/api/uploads/images/{own}"));
    }

    [Fact]
    public async Task Guest_PrintsInBulkFromAFile_ButNotFromAWebAddress()
    {
        var admin = await AdminAsync();
        var template = await TemplateAsync(admin, isPublic: true);
        var secret = await TemplateAsync(admin, isPublic: false);
        var guest = NewClient();

        static MultipartFormDataContent Csv(int templateId) =>
            new() { { new StringContent("name;port\nA;1\nB;2\n"), "file", "ports.csv" }, { new StringContent($"{templateId}"), "templateId" } };

        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsync("/api/print-data/parse", Csv(template.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsync("/api/print-data/parse", Csv(secret.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync($"/api/templates/{template.Id}/check-rows", new { rows = new[] { new { } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync($"/api/templates/{secret.Id}/check-rows", new { rows = new[] { new { } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync("/api/print-data/fetch", new { templateId = template.Id, url = "http://127.0.0.1/" })).StatusCode);

        var printed = await guest.PostAsJsonAsync(
            "/api/print-jobs",
            new CreatePrintJobRequest(template.Id, null, null, [new PrintJobItemRequest([], 1), new PrintJobItemRequest([], 2)]), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, printed.StatusCode);
        Assert.Equal(2, (await printed.Content.ReadFromJsonAsync<PrintJobResponse>(JsonOptions))!.Items.Count);
    }

    [Fact]
    public async Task TheServersFolder_IsForAccountsOnly()
    {
        static async Task<string?> PathAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>("/api/health")).GetProperty("storagePath").GetString();

        Assert.NotEqual("", await PathAsync(NewClient()));
        var admin = await AdminAsync();
        Assert.Equal("", await PathAsync(NewClient()));
        Assert.NotEqual("", await PathAsync(admin));

        await admin.PutAsJsonAsync("/api/settings", new { guestPrinting = false });
        Assert.Equal("", await PathAsync(NewClient()));
    }

    [Theory]
    [InlineData("Could not send to 192.0.2.7:9100: Connection refused", false)]
    [InlineData("The printer isn't connected (/dev/usb/lp0 doesn't exist). Check the USB cable and that it's switched on.", false)]
    [InlineData("The printer stopped: /usr/lib/cups/filter/brother failed", false)]
    [InlineData("The printer has 12 mm tape loaded, but this label needs 24 mm tape. Load 24 mm tape, or use a template that's 12 mm high.", true)]
    public async Task Guest_SeesWhyAPrintFailed_WithoutAddressesAndPaths(string reason, bool shown)
    {
        var admin = await AdminAsync();
        var guest = NewClient();
        var job = await PrintedAsync(guest, (await TemplateAsync(admin, isPublic: true)).Id);

        for (var i = 0; i < 100 && (await guest.GetFromJsonAsync<PrintJobResponse>($"/api/print-jobs/{job.Id}", JsonOptions))!.CompletedAt is null; i++)
        {
            await Task.Delay(100);
        }

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().PrintJobItems
                .Where(item => item.PrintJobId == job.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ErrorMessage, PrintJobMapper.PrintingFailed + reason));
        }

        var seen = (await guest.GetFromJsonAsync<PrintJobResponse>($"/api/print-jobs/{job.Id}", JsonOptions))!.Items.Single().ErrorMessage!;
        Assert.StartsWith(PrintJobMapper.PrintingFailed, seen);
        Assert.Equal(shown, seen.Contains(reason));
        Assert.Contains(reason, (await admin.GetFromJsonAsync<PrintJobResponse>($"/api/print-jobs/{job.Id}", JsonOptions))!.Items.Single().ErrorMessage);
    }

    /// <summary>Calls every endpoint, so that a new one can't be open to guests by accident.</summary>
    [Fact]
    public async Task Guest_GetsIntoNothingElse()
    {
        await AdminAsync();
        var guest = NewClient();
        string[] open =
        [
            "GET api/templates", "GET api/templates/{id:int}", "GET api/templates/{id:int}/thumbnail", "POST api/templates/{id:int}/preview",
            "POST api/templates", "PUT api/templates/{id:int}", "DELETE api/templates/{id:int}",
            "POST api/templates/{id:int}/versions", "POST api/templates/{id:int}/duplicate", "POST api/templates/{id:int}/check-rows",
            "POST api/uploads/images", "GET api/uploads/images/{id:int}", "GET api/fonts", "GET api/fonts/file", "POST api/fonts/substitutes", "GET api/fonts/substitutes/{id}",
            "POST api/barcodes/encode",
            "POST api/print-data/parse",
            "GET api/printers", "GET api/printers/{id:int}/status", "GET api/printers/print-area",
            "POST api/print-jobs", "GET api/print-jobs/{id:int}", "POST api/print-jobs/{id:int}/cancel",
            "POST api/print-jobs/{id:int}/reprint-unprinted", "GET api/print-jobs/items/{itemId:int}/preview"
        ];
        var let = new List<string>();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null);

        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!.TrimStart('/');
            var url = "/" + System.Text.RegularExpressions.Regex.Replace(route, @"\{[^}]*\}", "999999");

            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                var response = await guest.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

                if (response.StatusCode != HttpStatusCode.Unauthorized)
                {
                    let.Add($"{method} {route}");
                }
            }
        }

        Assert.Equal(open.Order(), let.Order());
    }

    [Fact]
    public async Task OnlyAnAdminTurnsItOnOrOff()
    {
        // Without accounts everyone may change settings, but not this one.
        Assert.Equal(HttpStatusCode.Forbidden, (await NewClient().PutAsJsonAsync("/api/settings", new { guestPrinting = true })).StatusCode);

        var admin = await AdminAsync();
        var created = await (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest($"user-{Guid.NewGuid():N}"[..20], null, "User")))
            .Content.ReadFromJsonAsync<TemporaryPasswordResponse>(JsonOptions);
        var user = NewClient();
        await user.PostAsJsonAsync("/api/auth/login", new LoginRequest(created!.User.UserName, created.TemporaryPassword, false));
        await user.PutAsJsonAsync("/api/auth/password", new ChangePasswordRequest(created.TemporaryPassword, "users own password"));

        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync("/api/settings", new { guestPrinting = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.PutAsJsonAsync("/api/settings", new { unit = "mm" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(NewClient(), "/api/templates"));

        await admin.PutAsJsonAsync("/api/settings", new { guestPrinting = false });
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(NewClient(), "/api/templates"));
    }

    /// <summary>The web UI has to notice that the session ended, rather than quietly show less.</summary>
    [Fact]
    public async Task AnEndedSession_IsRefusedOnce_ThenGoesOnAsAGuest()
    {
        await AdminAsync();
        var client = NewClient();

        using (var scope = factory.Services.CreateScope())
        {
            var name = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Select(user => user.UserName).SingleAsync();
            var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(name, "correct horse battery", false));
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            // As after "reset password", which ends the account's sessions.
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.SecurityStamp, "changed"));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(client, "/api/templates"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/api/templates"));
    }
}
