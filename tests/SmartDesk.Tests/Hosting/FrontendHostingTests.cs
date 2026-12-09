using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Moq;
using SmartDesk.API.Hosting;

namespace SmartDesk.Tests.Hosting;

// The app's files served by the API itself, in the one-container image (ADR-0068): what search
// engines are told, Google's proof file, and nginx's own security headers.
public class FrontendHostingTests
{
    private const string Site = "https://smartdesk.onrender.com";

    [Fact]
    public void Robots_keeps_search_engines_off_the_api_and_the_screens_and_points_at_the_sitemap()
    {
        var robots = FrontendHosting.Robots(Site + "/");

        robots.Should().StartWith("User-agent: *\n");
        robots.Should().Contain("Disallow: /api/\n").And.Contain("Disallow: /door/\n").And.Contain("Disallow: /lobby\n")
            .And.Contain("Disallow: /check-in/\n").And.Contain("Disallow: /visit/\n")
            .And.Contain("Disallow: /reset-password\n");
        robots.Should().EndWith($"Sitemap: {Site}/sitemap.xml\n");
    }

    [Fact]
    public void The_sitemap_lists_the_public_pages()
    {
        var sitemap = XDocument.Parse(FrontendHosting.Sitemap(Site));

        sitemap.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value)
            .Should().Equal($"{Site}/", $"{Site}/login", $"{Site}/register");
    }

    [Theory]
    [InlineData("google1a2b3c4d5e6f7a8b", "google1a2b3c4d5e6f7a8b.html")]
    [InlineData(" google1a2b3c4d5e6f7a8b.html ", "google1a2b3c4d5e6f7a8b.html")]
    [InlineData("../appsettings.json", null)]
    [InlineData("index", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Googles_file_is_named_by_the_setting_only_when_it_is_one_google_gives(string? setting, string? name) =>
        FrontendHosting.GoogleFileName(setting).Should().Be(name);

    [Fact]
    public void The_security_headers_are_the_ones_nginx_reads()
    {
        var headers = FrontendHosting.ReadSecurityHeaders(Environment(), Settings(RepositoryFile("frontend", "security-headers.conf")));

        headers.Select(h => h.Name).Should().Equal(
            "Content-Security-Policy",
            "X-Frame-Options",
            "X-Content-Type-Options",
            "Referrer-Policy",
            "Cross-Origin-Opener-Policy",
            "Permissions-Policy");
        headers.Should().Contain(("X-Frame-Options", "DENY")).And.Contain(("Content-Security-Policy", "frame-ancestors 'none'"));
    }

    [Fact]
    public void Serving_the_app_without_its_security_headers_is_refused()
    {
        var act = () => FrontendHosting.ReadSecurityHeaders(Environment(), Settings(null));

        act.Should().Throw<InvalidOperationException>().WithMessage("*security-headers.conf must sit next to the app*");
    }

    // An empty folder as the content root: no headers file next to the app there.
    private static IWebHostEnvironment Environment() =>
        Mock.Of<IWebHostEnvironment>(e => e.ContentRootPath == Directory.CreateTempSubdirectory().FullName);

    private static IConfiguration Settings(string? headersFile) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Frontend:SecurityHeaders"] = headersFile })
            .Build();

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
