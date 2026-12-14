using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using SmartDesk.Infrastructure.Identity;

namespace SmartDesk.IntegrationTests;

// GET /api/auth/me/data over HTTP (ADR-0073): the caller's own data as a file to save, kept out of
// caches, and limited to a few a minute.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PersonalDataTests(PostgresApiFixture fixture)
{
    [Fact]
    public async Task Someone_downloads_their_own_data_as_a_file_to_keep()
    {
        var ayse = Bearer((await LoginAsync("employee1@smartdesk.local")).AccessToken);

        var response = await ayse.GetAsync("/api/auth/me/data");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        (response.Content.Headers.ContentDisposition.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName).Should().MatchRegex(@"^smartdesk-my-data-\d{4}-\d{2}-\d{2}\.json$");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.CacheControl.Private.Should().BeTrue();

        // Turkish letters as they are, for a person reading it, and laid out on lines.
        var text = await response.Content.ReadAsStringAsync();
        text.Should().Contain("\"firstName\": \"Ayşe\"").And.Contain("\"lastName\": \"Yılmaz\"");
        var file = JsonDocument.Parse(text).RootElement;
        file.GetProperty("account").GetProperty("email").GetString().Should().Be("employee1@smartdesk.local");
        file.GetProperty("account").GetProperty("manager").GetString().Should().NotBeNullOrEmpty();
        file.GetProperty("signIns").EnumerateArray()
            .Should().Contain(s => s.GetProperty("method").GetString() == "Password");
        file.GetProperty("browsers").GetArrayLength().Should().BeGreaterThan(0);
        file.GetProperty("timeZone").GetString().Should().NotBeNullOrEmpty();
        file.GetProperty("generatedAt").GetString().Should().MatchRegex(@"[+-]\d{2}:\d{2}$");
    }

    [Fact]
    public async Task Nobody_gets_one_without_signing_in()
    {
        var response = await fixture.CreateClient().GetAsync("/api/auth/me/data");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_few_a_minute_are_plenty_and_more_are_refused_saying_why()
    {
        var mehmet = Bearer((await LoginAsync("employee2@smartdesk.local")).AccessToken);

        for (var i = 0; i < 5; i++)
        {
            (await mehmet.GetAsync("/api/auth/me/data")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var refused = await mehmet.GetAsync("/api/auth/me/data");

        refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("downloaded your data");
    }

    private async Task<LoginBody> LoginAsync(string email)
    {
        var response = await fixture.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new { email, password = IdentityDataSeeder.DemoPassword });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginBody>())!;
    }

    private HttpClient Bearer(string token)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed record LoginBody(string AccessToken);
}
