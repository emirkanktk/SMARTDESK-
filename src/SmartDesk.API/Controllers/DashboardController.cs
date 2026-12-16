using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartDesk.Application.Features.Dashboard.Queries.GetDashboard;
using SmartDesk.Application.Features.Dashboard.Queries.GetUsualDesk;

namespace SmartDesk.API.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public sealed class DashboardController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<DashboardDto> Get([FromQuery] string? timeZone, CancellationToken cancellationToken) =>
        sender.Send(new GetDashboardQuery(timeZone), cancellationToken);

    // The caller's usual desk and the next days they could book it (ADR-0075); 204 when they
    // have none, or there's no day to offer it on.
    [HttpGet("usual-desk")]
    [ProducesResponseType<UsualDeskDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetUsualDesk(CancellationToken cancellationToken) =>
        await sender.Send(new GetUsualDeskQuery(), cancellationToken) is { } desk ? Ok(desk) : NoContent();
}
