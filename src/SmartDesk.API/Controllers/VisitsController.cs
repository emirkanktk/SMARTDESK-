using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartDesk.API.RateLimiting;
using SmartDesk.Application.Features.Visits.Commands.CancelVisit;
using SmartDesk.Application.Features.Visits.Commands.CreateVisit;
using SmartDesk.Application.Features.Visits.Commands.NewVisitLink;
using SmartDesk.Application.Features.Visits.Commands.RecordInvitationStep;
using SmartDesk.Application.Features.Visits.Commands.RecordVisitStep;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Features.Visits.Queries.GetInvitation;
using SmartDesk.Application.Features.Visits.Queries.GetVisits;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;

namespace SmartDesk.API.Controllers;

// Visitors (ADR-0069): everyone registers their own and keeps track of them, Admins see a day's
// at reception, and a visitor, with nobody signed in, opens their invitation and says they've
// arrived with their own link's token - in a header, so it stays out of addresses and logs, as a
// lobby screen's.
[ApiController]
[Route("api/visits")]
[Authorize]
public sealed class VisitsController(ISender sender) : ControllerBase
{
    public const string TokenHeader = "X-Visit-Token";

    [HttpGet("mine")]
    [ProducesResponseType<IReadOnlyList<VisitDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<VisitDto>> Mine(CancellationToken cancellationToken) =>
        sender.Send(new GetMyVisitsQuery(), cancellationToken);

    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<IReadOnlyList<VisitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<IReadOnlyList<VisitDto>> OnDay(
        [FromQuery] DateOnly? date, [FromQuery] string? timeZone, CancellationToken cancellationToken) =>
        sender.Send(new GetVisitsOnDayQuery(date, timeZone), cancellationToken);

    // The answer carries the link to hand the visitor, shown this once.
    [HttpPost]
    [ProducesResponseType<NewVisitDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<NewVisitDto>> Create(CreateVisitCommand command, CancellationToken cancellationToken)
    {
        var created = await sender.Send(command, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("{id:guid}/link")]
    [ProducesResponseType<NewVisitDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<NewVisitDto> NewLink(Guid id, CancellationToken cancellationToken)
    {
        var renewed = await sender.Send(new NewVisitLinkCommand(id), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return renewed;
    }

    [HttpPost("{id:guid}/arrived")]
    [ProducesResponseType<VisitDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<VisitDto> Arrived(Guid id, CancellationToken cancellationToken) =>
        sender.Send(new RecordVisitStepCommand(id, VisitStep.Arrived), cancellationToken);

    [HttpPost("{id:guid}/left")]
    [ProducesResponseType<VisitDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<VisitDto> Left(Guid id, CancellationToken cancellationToken) =>
        sender.Send(new RecordVisitStepCommand(id, VisitStep.Left), cancellationToken);

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        await sender.Send(new CancelVisitCommand(id), cancellationToken);
        return NoContent();
    }

    [HttpGet("{id:guid}/invitation")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingSetup.VisitInvitationPolicy)]
    [ProducesResponseType<VisitInvitationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public Task<VisitInvitationDto> Invitation(
        Guid id, [FromHeader(Name = TokenHeader)] string? token, CancellationToken cancellationToken) =>
        sender.Send(new GetInvitationQuery(id, token), cancellationToken);

    [HttpPost("{id:guid}/invitation/arrived")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingSetup.VisitInvitationPolicy)]
    [ProducesResponseType<VisitInvitationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public Task<VisitInvitationDto> InvitationArrived(
        Guid id, [FromHeader(Name = TokenHeader)] string? token, CancellationToken cancellationToken) =>
        sender.Send(new RecordInvitationStepCommand(id, token, VisitStep.Arrived), cancellationToken);

    [HttpPost("{id:guid}/invitation/left")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingSetup.VisitInvitationPolicy)]
    [ProducesResponseType<VisitInvitationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public Task<VisitInvitationDto> InvitationLeft(
        Guid id, [FromHeader(Name = TokenHeader)] string? token, CancellationToken cancellationToken) =>
        sender.Send(new RecordInvitationStepCommand(id, token, VisitStep.Left), cancellationToken);
}
