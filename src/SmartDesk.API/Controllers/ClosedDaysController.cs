using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartDesk.Application.Features.ClosedDays.Commands.AddPublicHolidays;
using SmartDesk.Application.Features.ClosedDays.Commands.CreateClosedDay;
using SmartDesk.Application.Features.ClosedDays.Commands.DeleteClosedDay;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDayPlan;
using SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDays;
using SmartDesk.Application.Features.ClosedDays.Queries.GetPublicHolidays;
using SmartDesk.Domain.Constants;

namespace SmartDesk.API.Controllers;

// The days the office is closed (ADR-0071): everyone reads them - the booking screens show them -
// and Admins close days, or open them again.
[ApiController]
[Route("api/closed-days")]
[Authorize]
public sealed class ClosedDaysController(ISender sender) : ControllerBase
{
    // `from` (2026-12-10) is the office's today when left out; `to` leaves no end.
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ClosedDayDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<IReadOnlyList<ClosedDayDto>> List([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        sender.Send(new GetClosedDaysQuery(from, to), cancellationToken);

    // What closing `date` - all day, or from `closesAt` (13:00) on - would do to its bookings.
    [HttpGet("plan")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<ClosedDayPlanDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<ClosedDayPlanDto> Plan([FromQuery] DateOnly date, [FromQuery] TimeOnly? closesAt, CancellationToken cancellationToken) =>
        sender.Send(new GetClosedDayPlanQuery(date, closesAt), cancellationToken);

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<ClosedDayDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClosedDayDto>> Create(CreateClosedDayCommand command, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await sender.Send(command, cancellationToken));

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await sender.Send(new DeleteClosedDayCommand(id), cancellationToken);
        return NoContent();
    }

    // Turkey's public holidays in `year`, and what closing each would do.
    [HttpGet("holidays/{year:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<IReadOnlyList<PublicHolidayDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IReadOnlyList<PublicHolidayDto>> Holidays(int year, CancellationToken cancellationToken) =>
        sender.Send(new GetPublicHolidaysQuery(year), cancellationToken);

    // Closes the office on the year's public holidays it isn't closed on yet.
    [HttpPost("holidays")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<IReadOnlyList<ClosedDayDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IReadOnlyList<ClosedDayDto>> AddHolidays(AddPublicHolidaysCommand command, CancellationToken cancellationToken) =>
        sender.Send(command, cancellationToken);
}
