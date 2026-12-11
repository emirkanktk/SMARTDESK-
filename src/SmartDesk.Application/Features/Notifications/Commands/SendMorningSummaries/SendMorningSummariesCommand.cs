using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Common.Security;
using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Notifications.Commands.SendMorningSummaries;

// Each working day's morning summary (ADR-0072), run every minute by the API's worker: from
// MorningSummary:At on the office's clock - up to NotificationRules.SummaryLateBy after it, for a
// server that was down then - on a day the office is open, it tells everyone with notifications on
// who has a booking that day, or a visitor coming, what the day holds. Returns how many it went to.
public sealed record SendMorningSummariesCommand : IRequest<int>;

public sealed class SendMorningSummariesCommandHandler(
    IApplicationDbContext db,
    IUserAccounts accounts,
    IPushSender push,
    IMorningSummaryTime summaryTime,
    TimeProvider timeProvider) : IRequestHandler<SendMorningSummariesCommand, int>
{
    public async Task<int> Handle(SendMorningSummariesCommand request, CancellationToken cancellationToken)
    {
        // Without the server's keys no notification goes anywhere, and the day isn't spent.
        if (push.PublicKey is null)
        {
            return 0;
        }

        var office = await db.OfficeHours.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (office is null)
        {
            return 0;
        }

        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(office.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var local = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        var today = DateOnly.FromDateTime(local);
        var time = TimeOnly.FromDateTime(local);
        if (!IsTimeFor(time) || !office.Workdays.HasFlag(RecurrenceRules.Flag(today.DayOfWeek)))
        {
            return 0;
        }

        // Not on a day the office is closed (ADR-0071), nor once it has shut on one it closes early.
        var closed = await db.ClosedDays.AsNoTracking().SingleOrDefaultAsync(d => d.Date == today, cancellationToken);
        if (closed is not null && (closed.ClosesAt is not { } closesAt || closesAt <= time))
        {
            return 0;
        }

        if (!await ClaimAsync(today, now, cancellationToken))
        {
            return 0;
        }

        var dayStart = zone.LocalToUtc(today.ToDateTime(TimeOnly.MinValue));
        var dayEnd = zone.LocalToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var summaries = await ComposeAsync(dayStart, dayEnd, now, closed, cancellationToken);
        foreach (var (person, summary) in summaries)
        {
            push.Queue(new PushNotice(PushTopic.MorningSummary, [person]) { Summary = summary });
        }

        var day = await db.MorningSummaryDays.SingleAsync(d => d.Date == today, cancellationToken);
        day.Recipients = summaries.Count;
        await db.SaveChangesAsync(cancellationToken);
        return summaries.Count;
    }

    private bool IsTimeFor(TimeOnly time)
    {
        var from = summaryTime.At;
        return time >= from && time < from.Add(NotificationRules.SummaryLateBy);
    }

    // The day is the row's key: whoever adds it first sends the day's summary, and nobody else does.
    // Claimed before anything goes, so a summary that fails halfway is lost rather than sent twice.
    private async Task<bool> ClaimAsync(DateOnly today, DateTime now, CancellationToken cancellationToken)
    {
        if (await db.MorningSummaryDays.AnyAsync(d => d.Date == today, cancellationToken))
        {
            return false;
        }

        db.MorningSummaryDays.Add(new MorningSummaryDay { Date = today, SentAt = now });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.DiscardChanges();
            return false;
        }
    }

    private async Task<List<(Guid Person, MorningSummary Summary)>> ComposeAsync(
        DateTime dayStart, DateTime dayEnd, DateTime now, ClosedDay? closesEarly, CancellationToken cancellationToken)
    {
        // Who could have one: everyone with a device that has notifications on, who hasn't turned
        // the summary off.
        var withDevices = await db.PushSubscriptions.AsNoTracking()
            .Select(s => s.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var turnedOff = await db.NotificationPreferences.AsNoTracking()
            .Where(p => !p.MorningSummary)
            .Select(p => p.UserId)
            .ToListAsync(cancellationToken);
        var candidates = withDevices.Except(turnedOff).ToList();
        if (candidates.Count == 0)
        {
            return [];
        }

        // The day's bookings that bring people in, as Who's in counts them (ADR-0063): confirmed
        // ones, each bringing its owner and whoever said they'd come.
        var bookings = await db.Reservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Confirmed && r.StartDateTime < dayEnd && r.EndDateTime > dayStart)
            .Select(r => new Booking(
                r.UserId,
                r.Resource.Name,
                r.StartDateTime,
                r.EndDateTime,
                r.Resource.Teams.Select(t => t.TeamId).ToList(),
                r.Attendees.Where(a => a.Response == AttendeeResponse.Accepted).Select(a => a.UserId).ToList()))
            .ToListAsync(cancellationToken);
        var visits = await db.Visits.AsNoTracking()
            .Where(v => v.ExpectedAt >= dayStart && v.ExpectedAt < dayEnd && v.ArrivedAt == null)
            .GroupBy(v => v.HostUserId)
            .Select(g => new { Host = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Host, g => g.Count, cancellationToken);

        // Only accounts that can sign in, each with their team (ADR-0020).
        var people = await accounts.ListAsync(new UserFilter(Status: AccountStatus.Active), cancellationToken);
        var teamOf = people.ToDictionary(p => p.Id, p => Teams.TeamOf(p.Id, [p.Role], p.ManagerId));
        var comings = bookings
            .SelectMany(b => b.Coming.Append(b.OwnerId).Distinct().Select(person => (Person: person, Booking: b)))
            .ToList();

        var summaries = new List<(Guid, MorningSummary)>();
        foreach (var person in candidates)
        {
            if (!teamOf.TryGetValue(person, out var team))
            {
                continue;
            }

            // Theirs still to come or under way, earliest first.
            var theirs = comings
                .Where(c => c.Person == person && c.Booking.End > now)
                .Select(c => c.Booking)
                .OrderBy(b => b.Start)
                .ThenBy(b => b.ResourceName, StringComparer.Ordinal)
                .ToList();
            var visitors = visits.GetValueOrDefault(person);
            if (theirs.Count == 0 && visitors == 0)
            {
                continue;
            }

            // Their teammates in that day, on what their team may use - whom Who's in marks as their
            // team for them (ADR-0063).
            var teamIn = team is not { } id
                ? 0
                : comings
                    .Where(c => c.Person != person
                        && teamOf.GetValueOrDefault(c.Person) == id
                        && (c.Booking.ResourceTeams.Count == 0 || c.Booking.ResourceTeams.Contains(id)))
                    .Select(c => c.Person)
                    .Distinct()
                    .Count();

            summaries.Add((person, new MorningSummary(
                theirs
                    .Take(NotificationRules.SummaryBookings)
                    .Select(b => new SummaryBooking(
                        b.ResourceName,
                        b.Start < dayStart ? dayStart : b.Start,
                        b.End > dayEnd ? dayEnd : b.End))
                    .ToList(),
                Math.Max(0, theirs.Count - NotificationRules.SummaryBookings),
                teamIn,
                visitors,
                closesEarly?.ClosesAt,
                closesEarly?.Name)));
        }

        return summaries;
    }

    private sealed record Booking(
        Guid OwnerId,
        string ResourceName,
        DateTime Start,
        DateTime End,
        List<Guid> ResourceTeams,
        List<Guid> Coming);
}
