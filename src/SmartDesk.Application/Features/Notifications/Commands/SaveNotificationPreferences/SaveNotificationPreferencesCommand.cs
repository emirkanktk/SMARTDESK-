using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Notifications.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.Notifications.Commands.SaveNotificationPreferences;

// The caller's notification preferences (ADR-0072), all of them at once: each kind on or off, and
// quiet hours - both ends, on the quarter hour - or none. They apply to every device the caller has
// notifications on in, from the next notification.
public sealed record SaveNotificationPreferencesCommand(
    bool MorningSummary,
    bool Reminders,
    bool Meetings,
    bool Bookings,
    bool Visitors,
    bool Announcements,
    TimeOnly? QuietFrom,
    TimeOnly? QuietUntil) : IRequest<NotificationPreferencesDto>;

public sealed class SaveNotificationPreferencesCommandValidator : AbstractValidator<SaveNotificationPreferencesCommand>
{
    public SaveNotificationPreferencesCommandValidator()
    {
        RuleFor(x => x.QuietFrom)
            .Cascade(CascadeMode.Stop)
            .Must((command, from) => from.HasValue == command.QuietUntil.HasValue)
            .WithMessage(_ => Messages.Notifications_QuietBothEnds)
            .Must(OnQuarterHour)
            .WithMessage(_ => Messages.OfficeHours_QuarterHours);

        RuleFor(x => x.QuietUntil)
            .Cascade(CascadeMode.Stop)
            .Must(OnQuarterHour)
            .WithMessage(_ => Messages.OfficeHours_QuarterHours)
            .Must((command, until) => until is null || until != command.QuietFrom)
            .WithMessage(_ => Messages.Notifications_QuietEmpty);
    }

    private static bool OnQuarterHour(TimeOnly? time) => time is null || RuleBounds.IsOnQuarterHour(time.Value);
}

public sealed class SaveNotificationPreferencesCommandHandler(
    IApplicationDbContext db, ICurrentUserService currentUser, IMorningSummaryTime summaryTime, TimeProvider timeProvider)
    : IRequestHandler<SaveNotificationPreferencesCommand, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(SaveNotificationPreferencesCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedException();
        var preferences = await db.NotificationPreferences.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (preferences is null)
        {
            preferences = new NotificationPreferences { UserId = userId };
            db.NotificationPreferences.Add(preferences);
        }

        preferences.MorningSummary = request.MorningSummary;
        preferences.Reminders = request.Reminders;
        preferences.Meetings = request.Meetings;
        preferences.Bookings = request.Bookings;
        preferences.Visitors = request.Visitors;
        preferences.Announcements = request.Announcements;
        preferences.QuietFrom = request.QuietFrom;
        preferences.QuietUntil = request.QuietUntil;
        preferences.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);

        return await SavedPreferences.ToDtoAsync(db, preferences, summaryTime, cancellationToken);
    }
}
