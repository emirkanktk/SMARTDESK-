using MediatR;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Notifications.Common;

namespace SmartDesk.Application.Features.Notifications.Queries.GetNotificationPreferences;

// What the caller wants on their devices (ADR-0072): every kind, at any hour, until they say
// otherwise.
public sealed record GetNotificationPreferencesQuery : IRequest<NotificationPreferencesDto>;

public sealed class GetNotificationPreferencesQueryHandler(
    IApplicationDbContext db, ICurrentUserService currentUser, IMorningSummaryTime summaryTime)
    : IRequestHandler<GetNotificationPreferencesQuery, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(GetNotificationPreferencesQuery request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedException();
        var preferences = await SavedPreferences.OfAsync(db, userId, cancellationToken);
        return await SavedPreferences.ToDtoAsync(db, preferences, summaryTime, cancellationToken);
    }
}
