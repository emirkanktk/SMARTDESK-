using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartDesk.Application.Features.Notifications.Commands.SaveNotificationPreferences;
using SmartDesk.Application.Features.Notifications.Common;
using SmartDesk.Application.Features.Notifications.Queries.GetNotificationPreferences;

namespace SmartDesk.API.Controllers;

// What the signed-in user wants on their phones and browsers (ADR-0072): each kind of notification
// on or off, and quiet hours. Everyone's own; every kind, at any hour, until they change it.
[ApiController]
[Route("api/notification-preferences")]
[Authorize]
public sealed class NotificationPreferencesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<NotificationPreferencesDto>(StatusCodes.Status200OK)]
    public Task<NotificationPreferencesDto> Get(CancellationToken cancellationToken) =>
        sender.Send(new GetNotificationPreferencesQuery(), cancellationToken);

    [HttpPut]
    [ProducesResponseType<NotificationPreferencesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<NotificationPreferencesDto> Save(SaveNotificationPreferencesCommand command, CancellationToken cancellationToken) =>
        sender.Send(command, cancellationToken);
}
