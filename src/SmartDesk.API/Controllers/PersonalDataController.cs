using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartDesk.API.RateLimiting;
using SmartDesk.Application.Features.PersonalData.Queries.GetMyData;

namespace SmartDesk.API.Controllers;

// The signed-in user's own data (ADR-0073): a copy of everything SmartDesk keeps about them, as a
// file to save - KVKK's right of access, without a request to anyone.
[ApiController]
[Route("api/auth/me/data")]
[Authorize]
public sealed class PersonalDataController(ISender sender) : ControllerBase
{
    // Laid out for a person to read as well as a program: indented, and with Turkish letters as
    // they are rather than escaped.
    private static readonly JsonSerializerOptions FileJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() },
    };

    [HttpGet]
    [EnableRateLimiting(RateLimitingSetup.DataExportPolicy)]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Download(CancellationToken cancellationToken)
    {
        var data = await sender.Send(new GetMyDataQuery(), cancellationToken);

        // Someone's whole record: no cache along the way keeps a copy.
        Response.Headers.CacheControl = "private, no-store";
        return File(
            JsonSerializer.SerializeToUtf8Bytes(data, FileJson),
            "application/json",
            $"smartdesk-my-data-{data.GeneratedAt:yyyy-MM-dd}.json");
    }
}
