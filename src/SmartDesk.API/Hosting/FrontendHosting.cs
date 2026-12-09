using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using SmartDesk.Infrastructure;

namespace SmartDesk.API.Hosting;

// The app's own files, served by the API itself when they're next to it (ADR-0068): the
// production build in wwwroot, where the one-container image for the cloud (deploy/Dockerfile)
// puts it. nginx does this in docker-compose (ADR-0031), and these follow its rules: every file
// gets the security headers of the same security-headers.conf (ADR-0060), the files with a hash
// in their names are kept a year and the rest are checked again on every visit, and each of the
// app's routes is answered with index.html. With it come robots.txt and sitemap.xml for search
// engines, and Google's file for proving the site is yours (Seo:GoogleSiteVerification).
public static partial class FrontendHosting
{
    public const string SecurityHeadersFile = "security-headers.conf";

    // Answered by the API, never by index.html.
    private static readonly string[] ServerPaths = ["/api", "/hubs", "/health", "/openapi", "/swagger"];

    // The service worker's own scripts have no hash in their names: kept a year, they'd keep a
    // phone on an old release (ADR-0054).
    private static readonly HashSet<string> WorkerScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "/ngsw-worker.js", "/smartdesk-worker.js", "/safety-worker.js", "/worker-basic.min.js",
    };

    private static readonly HashSet<string> HashedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".css", ".woff", ".woff2",
    };

    // Search engines may read the public pages; the API, the door and lobby screens, and the
    // links with a code or a token in them - a visitor's invitation (ADR-0069) among them - are no
    // business of theirs.
    private static readonly string[] Disallowed =
        ["/api/", "/hubs/", "/door/", "/lobby", "/check-in/", "/visit/", "/reset-password", "/change-password"];

    private static readonly string[] PublicPages = ["/", "/login", "/register"];

    public static bool HasFrontend(this IWebHostEnvironment environment) =>
        environment.WebRootFileProvider.GetFileInfo("index.html").Exists;

    // Compression for the app's files only: the API's answers stay as they are, so a secret in one
    // can't be guessed at from its compressed size (BREACH).
    public static IServiceCollection AddFrontendHosting(this IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/manifest+json", "image/svg+xml"]);
        });
        return services;
    }

    // Everything that isn't the API's (/api, /hubs, /health) is answered here, before anyone asks
    // who's signed in: a missing file is a 404, never a "sign in first".
    public static void UseFrontendFiles(this WebApplication app)
    {
        var headers = ReadSecurityHeaders(app.Environment, app.Configuration);
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".webmanifest"] = "application/manifest+json";
        // Search Console's HTML file: "google1a2b3c4d5e6f.html", saying its own name. The setting
        // takes the name with or without ".html".
        var googleFile = GoogleFileName(app.Configuration["Seo:GoogleSiteVerification"]);

        app.UseWhen(context => !IsServerPath(context.Request.Path), branch => branch.UseResponseCompression());

        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (IsServerPath(request.Path) || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)))
            {
                await next(context);
                return;
            }

            var site = context.RequestServices.GetRequiredService<IOptions<AppOptions>>().Value.FrontendUrl;
            var path = request.Path.Value ?? "/";
            if (path == "/robots.txt")
            {
                await Results.Text(Robots(site), "text/plain", Encoding.UTF8).ExecuteAsync(context);
            }
            else if (path == "/sitemap.xml")
            {
                await Results.Text(Sitemap(site), "application/xml", Encoding.UTF8).ExecuteAsync(context);
            }
            else if (googleFile is not null && path == $"/{googleFile}")
            {
                await Results.Text($"google-site-verification: {googleFile}", "text/html", Encoding.UTF8).ExecuteAsync(context);
            }
            else
            {
                // A route of the app - no extension - gets index.html; the router takes it from
                // there.
                if (!Path.HasExtension(path))
                {
                    request.Path = "/index.html";
                }

                await next(context);
            }
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = types,
            OnPrepareResponse = file =>
            {
                var response = file.Context.Response;
                response.Headers.CacheControl = IsKeptAYear(file.Context.Request.Path)
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
                foreach (var (name, value) in headers)
                {
                    response.Headers[name] = value;
                }
            },
        });

        // A file the build doesn't have.
        app.Use((context, next) =>
        {
            if (IsServerPath(context.Request.Path))
            {
                return next(context);
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
    }

    public static string Robots(string frontendUrl)
    {
        var text = new StringBuilder("User-agent: *\n");
        foreach (var path in Disallowed)
        {
            text.Append("Disallow: ").Append(path).Append('\n');
        }

        return text.Append("Sitemap: ").Append(frontendUrl.TrimEnd('/')).Append("/sitemap.xml\n").ToString();
    }

    public static string Sitemap(string frontendUrl)
    {
        var root = frontendUrl.TrimEnd('/');
        var text = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n")
            .Append("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        foreach (var page in PublicPages)
        {
            text.Append("  <url><loc>").Append(SecurityElement.Escape(root + page)).Append("</loc></url>\n");
        }

        return text.Append("</urlset>\n").ToString();
    }

    // "google1a2b3c4d5e6f.html", or null when it isn't set or isn't a name Google gives.
    public static string? GoogleFileName(string? setting)
    {
        var name = setting?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (!name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            name += ".html";
        }

        return GoogleFile().IsMatch(name) ? name : null;
    }

    // `add_header Name "value" always;`, as nginx reads them from the same file. The image puts
    // it next to the app (Frontend:SecurityHeaders names another); serving the app without it
    // would leave its pages without them, so the app doesn't start.
    public static IReadOnlyList<(string Name, string Value)> ReadSecurityHeaders(
        IWebHostEnvironment environment,
        IConfiguration configuration)
    {
        var path = configuration["Frontend:SecurityHeaders"] is { Length: > 0 } named
            ? named
            : Path.Combine(environment.ContentRootPath, SecurityHeadersFile);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"{SecurityHeadersFile} must sit next to the app when it serves the frontend from wwwroot (ADR-0068): " +
                "copy frontend/security-headers.conf there.");
        }

        return AddHeader().Matches(File.ReadAllText(path))
            .Select(match => (match.Groups[1].Value, match.Groups[2].Value))
            .ToList();
    }

    private static bool IsServerPath(PathString path) =>
        ServerPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsKeptAYear(PathString path) =>
        !WorkerScripts.Contains(path.Value ?? string.Empty)
        && HashedExtensions.Contains(Path.GetExtension(path.Value ?? string.Empty));

    [GeneratedRegex("^\\s*add_header\\s+(\\S+)\\s+\"([^\"]*)\"", RegexOptions.Multiline)]
    private static partial Regex AddHeader();

    [GeneratedRegex("^google[0-9a-f]{8,32}\\.html$", RegexOptions.IgnoreCase)]
    private static partial Regex GoogleFile();
}
