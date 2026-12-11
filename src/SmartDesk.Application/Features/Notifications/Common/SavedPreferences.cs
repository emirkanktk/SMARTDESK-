using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.Notifications.Common;

// Reading someone's notification preferences (ADR-0072) for their profile.
internal static class SavedPreferences
{
    // What they saved, or what someone who never did has: every kind, at any hour.
    public static async Task<NotificationPreferences> OfAsync(
        IApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken)
            ?? new NotificationPreferences { UserId = userId };

    public static async Task<NotificationPreferencesDto> ToDtoAsync(
        IApplicationDbContext db,
        NotificationPreferences preferences,
        IMorningSummaryTime summaryTime,
        CancellationToken cancellationToken)
    {
        var zone = await db.OfficeHours.AsNoTracking().Select(h => h.TimeZone).FirstOrDefaultAsync(cancellationToken)
            ?? TimeZoneInfo.Utc.Id;
        return NotificationPreferencesDto.From(preferences, summaryTime.At, zone);
    }
}
