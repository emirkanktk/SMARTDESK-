using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SmartDesk.IntegrationTests;

// The one-container image's way of serving the app (ADR-0068): the API hands out the frontend's
// build from wwwroot, with nginx's headers and caching, index.html for each of the app's routes,
// and the files search engines ask for - while the API stays the API.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class FrontendHostingTests(PostgresApiFixture fixture) : IDisposable
{
    private const string Address = "https://smartdesk.example.com";
    private const string GoogleFile = "google0123456789abcdef.html";

    private readonly DirectoryInfo _webRoot = Directory.CreateTempSubdirectory("smartdesk-wwwroot-");

    public void Dispose() => _webRoot.Delete(recursive: true);

    [Fact]
    public async Task Each_route_of_the_app_gets_index_html_with_its_headers_checked_again_on_every_visit()
    {
        using var site = Site();
        var client = site.CreateClient();

        foreach (var path in new[] { "/", "/floor-plan?floor=5th%20Floor", $"/door/{Guid.NewGuid()}" })
        {
            var response = await client.GetAsync(path);

            response.StatusCode.Should().Be(HttpStatusCode.OK, path);
            (await response.Content.ReadAsStringAsync()).Should().Contain("<title>SmartDesk</title>");
            response.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
            response.Headers.CacheControl!.NoCache.Should().BeTrue();
            response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
            response.Headers.GetValues("Content-Security-Policy").Should().Equal("frame-ancestors 'none'");
            response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        }
    }

    [Fact]
    public async Task Hashed_files_are_kept_a_year_the_service_worker_and_the_manifest_are_not_and_a_missing_file_is_missing()
    {
        using var site = Site();
        var client = site.CreateClient();

        var script = await client.GetAsync("/main-ABCD1234.js");
        var worker = await client.GetAsync("/ngsw-worker.js");
        var manifest = await client.GetAsync("/manifest.webmanifest");

        script.Headers.CacheControl!.ToString().Should().Be("public, max-age=31536000, immutable");
        script.Headers.GetValues("Referrer-Policy").Should().Equal("same-origin");
        worker.Headers.CacheControl!.NoCache.Should().BeTrue();
        manifest.Content.Headers.ContentType!.MediaType.Should().Be("application/manifest+json");
        (await client.GetAsync("/chunk-MISSING1.js")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_api_stays_the_api()
    {
        using var site = Site();
        var client = site.CreateClient();

        (await client.GetAsync("/api/announcements")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var unknown = await client.GetAsync("/api/no-such-thing");
        unknown.StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await unknown.Content.ReadAsStringAsync()).Should().NotContain("<title>SmartDesk</title>");
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Search_engines_get_robots_txt_a_sitemap_and_googles_file()
    {
        using var site = Site();
        var client = site.CreateClient();

        var robots = await client.GetStringAsync("/robots.txt");
        var sitemap = await client.GetStringAsync("/sitemap.xml");
        var google = await client.GetAsync($"/{GoogleFile}");

        robots.Should().Contain("Disallow: /api/").And.Contain($"Sitemap: {Address}/sitemap.xml");
        sitemap.Should().Contain($"<loc>{Address}/</loc>").And.Contain($"<loc>{Address}/register</loc>");
        google.StatusCode.Should().Be(HttpStatusCode.OK);
        (await google.Content.ReadAsStringAsync()).Should().Be($"google-site-verification: {GoogleFile}");
    }

    // The API with a build in its web root, as deploy/Dockerfile lays it out.
    private WebApplicationFactory<Program> Site()
    {
        Write("index.html", "<!doctype html><html><head><title>SmartDesk</title></head><body></body></html>");
        Write("main-ABCD1234.js", "console.log('app');");
        Write("ngsw-worker.js", "self.addEventListener('fetch', () => {});");
        Write("manifest.webmanifest", "{\"name\":\"SmartDesk\"}");
        return fixture.WithWebHostBuilder(builder =>
        {
            builder.UseWebRoot(_webRoot.FullName);
            builder.UseSetting("Frontend:SecurityHeaders", RepositoryFile("frontend", "security-headers.conf"));
            builder.UseSetting("Seo:GoogleSiteVerification", GoogleFile);
            builder.UseSetting("App:FrontendUrl", Address);
        });
    }

    private void Write(string name, string content) =>
        File.WriteAllText(Path.Combine(_webRoot.FullName, name), content);

    private static string RepositoryFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartDesk.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new DirectoryNotFoundException("SmartDesk.slnx"), .. parts]);
    }
}
