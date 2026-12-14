using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Audit.Common;

namespace SmartDesk.Application.Features.PersonalData.Queries.GetMyData;

// A copy of everything SmartDesk keeps about the caller (ADR-0073) - the right of access in KVKK
// (Law 6698) article 11: their account; how and where they sign in; what they booked, were invited
// to, waited for, were told, reported and expect; what they chose; and the history of what they did
// and of what was done to their account. No secret is in it - no password hash, token, key, nor the
// address a push service reaches a device at - only whether there is one.
public sealed record GetMyDataQuery : IRequest<MyDataDto>;

public sealed class GetMyDataQueryHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IUserAccounts accounts,
    IUserSessions sessions,
    IKnownDevices knownDevices,
    IPasskeys passkeys,
    IIdentityService identity,
    TimeProvider timeProvider) : IRequestHandler<GetMyDataQuery, MyDataDto>
{
    public async Task<MyDataDto> Handle(GetMyDataQuery request, CancellationToken cancellationToken)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException();
        var account = await accounts.FindAsync(me, cancellationToken) ?? throw new UnauthorizedException();
        var zoneId = await db.OfficeHours.AsNoTracking().Select(h => h.TimeZone).FirstOrDefaultAsync(cancellationToken)
            ?? TimeZoneInfo.Utc.Id;
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var found) ? found : TimeZoneInfo.Utc;
        DateTimeOffset At(DateTime utc) =>
            TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone);
        DateTimeOffset? AtOrNull(DateTime? utc) => utc is { } value ? At(value) : null;

        var bookings = await db.Reservations.AsNoTracking()
            .Where(r => r.UserId == me)
            .Select(r => new
            {
                r.Id,
                Resource = r.Resource.Name,
                r.StartDateTime,
                r.EndDateTime,
                r.Status,
                r.Note,
                r.ReminderMinutes,
                r.CheckedInAt,
                r.ReleasedAt,
                r.RequestedAt,
                r.DecidedAt,
                r.DeclineReason,
                r.SeriesId,
                Invited = r.Attendees.Select(a => new { a.UserId, a.Response }).ToList(),
            })
            .ToListAsync(cancellationToken);
        var invitations = await db.ReservationAttendees.AsNoTracking()
            .Where(a => a.UserId == me)
            .Select(a => new
            {
                a.ReservationId,
                Resource = a.Reservation.Resource.Name,
                a.Reservation.StartDateTime,
                a.Reservation.EndDateTime,
                a.Reservation.Status,
                Organizer = a.Reservation.UserId,
                a.Response,
                a.RespondedAt,
                a.DeclineReason,
            })
            .ToListAsync(cancellationToken);
        var series = await db.ReservationSeries.AsNoTracking().Where(s => s.UserId == me).ToListAsync(cancellationToken);
        var waiting = await db.WaitlistEntries.AsNoTracking()
            .Where(w => w.UserId == me)
            .Select(w => new { Resource = w.Resource.Name, w.StartDateTime, w.EndDateTime, w.CreatedAt })
            .ToListAsync(cancellationToken);
        var inbox = await db.InboxMessages.AsNoTracking().Where(m => m.RecipientId == me).ToListAsync(cancellationToken);
        var reports = await db.IssueReports.AsNoTracking()
            .Where(i => i.ReportedByUserId == me)
            .Select(i => new
            {
                Resource = i.Resource.Name,
                i.Category,
                i.Description,
                i.IsBlocking,
                i.Status,
                HasPhoto = i.Photo != null,
                i.CreatedAt,
                i.ResolvedAt,
            })
            .ToListAsync(cancellationToken);
        var visitors = await db.Visits.AsNoTracking().Where(v => v.HostUserId == me).ToListAsync(cancellationToken);
        var favourites = await db.FavoriteResources.AsNoTracking()
            .Where(f => f.UserId == me)
            .Select(f => new { Resource = f.Resource.Name, f.CreatedAt })
            .ToListAsync(cancellationToken);
        var devices = await db.PushSubscriptions.AsNoTracking()
            .Where(s => s.UserId == me)
            .Select(s => new { s.Endpoint, s.SavedAt })
            .ToListAsync(cancellationToken);
        var choices = await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == me, cancellationToken);
        var calendar = await db.CalendarFeeds.AsNoTracking().SingleOrDefaultAsync(f => f.UserId == me, cancellationToken);

        // What they did, and what was done to their account: its name, its role.
        var id = me.ToString();
        var roleOf = id + "|";
        var history = await db.AuditEntries.AsNoTracking()
            .Where(a => a.UserId == me
                || (a.EntityType == AuditEntityTypes.User && a.EntityId == id)
                || (a.EntityType == AuditEntityTypes.UserRole && a.EntityId.StartsWith(roleOf)))
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

        var names = await identity.GetDisplayNamesAsync(
            bookings.SelectMany(b => b.Invited.Select(a => a.UserId))
                .Concat(invitations.Select(i => i.Organizer))
                .Concat(inbox.Select(m => m.SenderId).OfType<Guid>())
                .Distinct()
                .ToList(),
            cancellationToken);
        string? NameOf(Guid? person) => person is { } value ? names.GetValueOrDefault(value) : null;

        return new MyDataDto(
            At(timeProvider.GetUtcNow().UtcDateTime),
            zone.Id,
            new MyAccount(
                account.Id,
                account.FirstName,
                account.LastName,
                account.Email,
                account.Role,
                account.Status,
                account.ManagerName,
                At(account.CreatedAt),
                account.Language),
            (await sessions.ListKeptAsync(me, cancellationToken))
                .Select(s => new MySignIn(At(s.StartedAt), At(s.LastActiveAt), AtOrNull(s.EndedAt), At(s.ExpiresAt), s.Method, s.UserAgent))
                .ToList(),
            (await knownDevices.ListAsync(me, cancellationToken))
                .Select(d => new MyBrowser(At(d.FirstSeenAt), At(d.LastSeenAt)))
                .ToList(),
            (await passkeys.ListAsync(me, cancellationToken))
                .Select(p => new MyPasskey(p.Name, TimeZoneInfo.ConvertTime(p.CreatedAt, zone), p.Synced))
                .ToList(),
            devices
                .OrderByDescending(d => d.SavedAt)
                .Select(d => new MyNotificationDevice(PushService(d.Endpoint), At(d.SavedAt)))
                .ToList(),
            choices is null
                ? null
                : new MyNotificationChoices(
                    choices.MorningSummary,
                    choices.Reminders,
                    choices.Meetings,
                    choices.Bookings,
                    choices.Visitors,
                    choices.Announcements,
                    choices.QuietFrom,
                    choices.QuietUntil,
                    At(choices.UpdatedAt)),
            calendar is null ? null : new MyCalendarLink(At(calendar.CreatedAt), AtOrNull(calendar.LastFetchedAt)),
            favourites
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => new MyFavourite(f.Resource, At(f.CreatedAt)))
                .ToList(),
            bookings
                .OrderByDescending(b => b.StartDateTime)
                .Select(b => new MyBooking(
                    b.Id,
                    b.Resource,
                    At(b.StartDateTime),
                    At(b.EndDateTime),
                    b.Status,
                    b.Note,
                    b.ReminderMinutes,
                    AtOrNull(b.CheckedInAt),
                    AtOrNull(b.ReleasedAt),
                    AtOrNull(b.RequestedAt),
                    AtOrNull(b.DecidedAt),
                    b.DeclineReason,
                    b.SeriesId,
                    b.Invited.Select(a => new MyInvitee(NameOf(a.UserId), a.Response)).ToList()))
                .ToList(),
            invitations
                .OrderByDescending(i => i.StartDateTime)
                .Select(i => new MyInvitation(
                    i.ReservationId,
                    i.Resource,
                    At(i.StartDateTime),
                    At(i.EndDateTime),
                    i.Status,
                    NameOf(i.Organizer),
                    i.Response,
                    AtOrNull(i.RespondedAt),
                    i.DeclineReason))
                .ToList(),
            series
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => new MySeries(s.Id, s.Frequency, s.Interval, s.DaysOfWeek, s.Until, At(s.CreatedAt)))
                .ToList(),
            waiting
                .OrderByDescending(w => w.StartDateTime)
                .Select(w => new MyWaitingListEntry(w.Resource, At(w.StartDateTime), At(w.EndDateTime), At(w.CreatedAt)))
                .ToList(),
            inbox
                .OrderByDescending(m => m.CreatedAt)
                .Select(m => new MyInboxMessage(
                    m.Kind,
                    NameOf(m.SenderId),
                    m.ResourceName,
                    At(m.StartDateTime),
                    At(m.EndDateTime),
                    m.Note,
                    m.Reason,
                    At(m.CreatedAt),
                    AtOrNull(m.ReadAt)))
                .ToList(),
            reports
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new MyProblemReport(
                    r.Resource, r.Category, r.Description, r.IsBlocking, r.Status, r.HasPhoto, At(r.CreatedAt), AtOrNull(r.ResolvedAt)))
                .ToList(),
            visitors
                .OrderByDescending(v => v.ExpectedAt)
                .Select(v => new MyVisitor(
                    v.VisitorName, v.VisitorCompany, At(v.ExpectedAt), v.Note, v.WelcomeOnLobby, AtOrNull(v.ArrivedAt), AtOrNull(v.LeftAt)))
                .ToList(),
            history
                .Select(a => new MyHistoryEntry(
                    At(a.At), a.EntityType, a.Action, a.Label, a.UserId == me, JsonSerializer.Deserialize<JsonElement>(a.Changes)))
                .ToList());
    }

    // "web.push.apple.com": whose service it is, which is all the address says about the device.
    private static string PushService(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ? uri.Host : string.Empty;
}
