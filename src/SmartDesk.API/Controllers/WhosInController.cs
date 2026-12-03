using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartDesk.Application.Features.WhosIn.Queries.GetOfficeWeek;
using SmartDesk.Application.Features.WhosIn.Queries.GetTeammates;
using SmartDesk.Application.Features.WhosIn.Queries.GetWhosIn;

namespace SmartDesk.API.Controllers;

[ApiController]
[Route("api/whos-in")]
[Authorize]
public sealed class WhosInController(ISender sender) : ControllerBase
{
    // Who's in the office on a day (ADR-0063): `date` (2026-11-26) is today when left out, and
    // `timeZone` (an IANA id) says where that day begins and ends, UTC when left out.
    [HttpGet]
    [ProducesResponseType<WhosInDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<WhosInDto> Get([FromQuery] DateOnly? date, [FromQuery] string? timeZone, CancellationToken cancellationToken) =>
        sender.Send(new GetWhosInQuery(date, timeZone), cancellationToken);

    // How many people are in each day of the week `date` falls in, Monday first (ADR-0067):
    // the dashboard's chart. `date` and `timeZone` work as above.
    [HttpGet("week")]
    [ProducesResponseType<OfficeWeekDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<OfficeWeekDto> GetWeek([FromQuery] DateOnly? date, [FromQuery] string? timeZone, CancellationToken cancellationToken) =>
        sender.Send(new GetOfficeWeekQuery(date, timeZone), cancellationToken);

    // The ids of the others in the caller's team (ADR-0066): whose bookings the floor plan
    // colours as the team's. Empty outside a team.
    [HttpGet("teammates")]
    [ProducesResponseType<TeammatesDto>(StatusCodes.Status200OK)]
    public Task<TeammatesDto> GetTeammates(CancellationToken cancellationToken) =>
        sender.Send(new GetTeammatesQuery(), cancellationToken);
}
