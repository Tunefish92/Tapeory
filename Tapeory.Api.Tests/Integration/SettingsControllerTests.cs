using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tapeory.Api.Controllers;
using Tapeory.Api.Settings;
using Tapeory.Api.Updates;

namespace Tapeory.Api.Tests.Integration;

[Collection(IntegrationTestCollection.Name)]
public sealed class SettingsControllerTests(TapeoryWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Update_PersistsValues_AndGetReturnsThem()
    {
        var response = await _client.PutAsJsonAsync("/api/settings", new { language = "de", theme = "dark", unit = "inch" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stored = await _client.GetFromJsonAsync<AppSettingsResponse>("/api/settings", JsonOptions);
        Assert.Equal(new AppSettingsResponse("de", "dark", "inch"), stored);
    }

    [Fact]
    public async Task PreReleases_AreOffUntilSwitchedOn_AndTheUpdateCheckStillAnswers()
    {
        await _client.PutAsJsonAsync("/api/settings", new { preReleases = false });
        var before = await _client.GetFromJsonAsync<AppSettingsResponse>("/api/settings", JsonOptions);

        var response = await _client.PutAsJsonAsync("/api/settings", new { preReleases = true });
        var after = await response.Content.ReadFromJsonAsync<AppSettingsResponse>(JsonOptions);
        var check = await _client.GetAsync("/api/updates");
        await _client.PutAsJsonAsync("/api/settings", new { preReleases = false });

        Assert.False(before!.PreReleases);
        Assert.True(after!.PreReleases);
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
    }

    [Fact]
    public async Task Installed_OnANewDatabase_IsNotAnUpdate()
    {
        var installed = await _client.GetFromJsonAsync<InstalledVersionResponse>("/api/updates/installed", JsonOptions);

        Assert.Equal(UpdateChecker.CurrentVersion, installed!.Version);
        Assert.False(installed.Updated);
    }

    [Fact]
    public async Task Update_IsPartial_LeavingOmittedValuesAlone()
    {
        await _client.PutAsJsonAsync("/api/settings", new { language = "it", theme = "light", unit = "mm" });

        var response = await _client.PutAsJsonAsync("/api/settings", new { unit = "inch" });
        var updated = await response.Content.ReadFromJsonAsync<AppSettingsResponse>(JsonOptions);

        Assert.Equal(new AppSettingsResponse("it", "light", "inch"), updated);
    }

    [Theory]
    [InlineData("""{"unit":"cm"}""")]
    [InlineData("""{"theme":"blue"}""")]
    [InlineData("""{"language":"sw"}""")]
    public async Task Update_RejectsUnknownValues(string body)
    {
        var response = await _client.PutAsync("/api/settings", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("zh")]
    public async Task Update_AcceptsEverySupportedLanguage(string language)
    {
        var response = await _client.PutAsJsonAsync("/api/settings", new { language });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<AppSettingsResponse>(JsonOptions);
        Assert.Equal(language, updated!.Language);
    }
}

[Collection(IntegrationTestCollection.Name)]
public sealed class FontsControllerTests(TapeoryWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task List_ReturnsInstalledFamilies_AndEachCanBeDownloaded()
    {
        var families = await _client.GetFromJsonAsync<string[]>("/api/fonts");
        Assert.NotNull(families);

        foreach (var family in families.Take(2))
        {
            var response = await _client.GetAsync($"/api/fonts/file?family={Uri.EscapeDataString(family)}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.StartsWith("font/", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task File_Returns404_ForAFontThatIsNotInstalled()
    {
        var response = await _client.GetAsync("/api/fonts/file?family=Definitely%20Not%20Installed%207f3a");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Substitutes_NamesTheFontsForCharactersTheFamilyLacks_AndServesThem()
    {
        var character = Unit.SubstituteFontsTests.LackingCharacter();

        var response = await _client.PostAsJsonAsync(
            "/api/fonts/substitutes", new { family = "Bebas Neue", weight = "normal", text = $"A{character}\U0010FFFD" });
        var body = await response.Content.ReadFromJsonAsync<SubstitutesResponse>();

        var font = Assert.Single(body!.Fonts);
        Assert.Equal(character, font.Characters);
        Assert.Equal("\U0010FFFD", body.Missing);

        var file = await _client.GetAsync($"/api/fonts/substitutes/{font.Id}");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.StartsWith("font/", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/fonts/substitutes/unknown")).StatusCode);
    }
}
