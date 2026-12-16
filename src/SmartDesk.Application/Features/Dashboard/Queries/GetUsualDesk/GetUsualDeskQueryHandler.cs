using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Resources.Common;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Dashboard.Queries.GetUsualDesk;

// The usual desk (ADR-0075): of the desks the caller may still use, the one they've booked
// most in the last eight weeks and ahead - at least twice - the most recently booked of those
// that tie. Their usual time is the start and end they've booked it for most, on the office's
// clock; the most recent of those that tie.
//
// The days are the next few the office is open, from today, on which the kind's rules let the
// usual time be booked (ADR-0046) - not a closed day (ADR-0071), not too far ahead. Today
// counts while half an hour of that time is still to come, from the next quarter hour. What
// the booking checks itself - how many one person may have - is left to the booking.
public sealed class GetUsualDeskQueryHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    BookingPolicy policy,
    TimeProvider timeProvider) : IRequestHandler<GetUsualDeskQuery, UsualDeskDto?>
{
    // How far back the bookings that make a habit go; those still to come count too.
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(56);

    // Booked once is a choice; twice, a habit.
    public const int MinTimesBooked = 2;

    // A working week to plan, not a calendar.
    public const int DaysShown = 5;

    // How far ahead days are looked for: past a run of holidays.
    public const int DaysLookedAhead = 28;

    public static readonly TimeSpan MinLeftToday = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan Quarter = TimeSpan.FromMinutes(15);

    public async Task<UsualDeskDto?> Handle(GetUsualDeskQuery request, CancellationToken cancellationToken)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var since = now - LookBack;

        var history = await db.Reservations
            .AsNoTracking()
            .Where(r => r.UserId == me
                && r.Status != ReservationStatus.Cancelled
                && r.Resource.ResourceTypeId == ResourceTypeIds.Desk
                && r.StartDateTime >= since)
            .Select(r => new PastBooking(r.ResourceId, r.StartDateTime, r.EndDateTime, r.ReminderMinutes))
            .ToListAsync(cancellationToken);
        if (history.Count < MinTimesBooked)
        {
            return null;
        }

        // A desk that's since become another team's isn't theirs to book (ADR-0022).
        var bookedIds = history.Select(b => b.ResourceId).Distinct().ToList();
        var usable = await db.Resources
            .AsNoTracking()
            .UsableBy(currentUser)
            .Where(r => bookedIds.Contains(r.Id))
            .Select(r => new DeskRow(r.Id, r.Name, r.Location, r.Status))
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        var usual = history
            .Where(b => usable.ContainsKey(b.ResourceId))
            .GroupBy(b => b.ResourceId)
            .Where(desk => desk.Count() >= MinTimesBooked)
            .OrderByDescending(desk => desk.Count())
            .ThenByDescending(desk => desk.Max(b => b.Start))
            .FirstOrDefault();
        if (usual is null)
        {
            return null;
        }

        // A booking over midnight has no time of day to keep to.
        var office = await OfficeWeeks.ForBookingAsync(db, now, cancellationToken);
        var times = usual
            .Select(b => (Booking: b, Start: Local(b.Start, office.Zone), End: Local(b.End, office.Zone)))
            .Where(b => b.Start.Date == b.End.Date && b.End > b.Start)
            .GroupBy(b => (From: TimeOnly.FromDateTime(b.Start), To: TimeOnly.FromDateTime(b.End)))
            .OrderByDescending(time => time.Count())
            .ThenByDescending(time => time.Max(b => b.Booking.Start))
            .FirstOrDefault();
        if (times is null)
        {
            return null;
        }

        var desk = usable[usual.Key];
        var limits = await policy.ForResourceAsync(desk.Id, cancellationToken);
        var slots = limits is null ? [] : Slots(office, limits, times.Key.From, times.Key.To, now);
        if (slots.Count == 0)
        {
            return null;
        }

        var days = await DaysAsync(me, desk, slots, cancellationToken);
        return new UsualDeskDto(
            desk.Id,
            desk.Name,
            desk.Location,
            usual.Count(),
            times.Key.From,
            times.Key.To,
            times.MaxBy(b => b.Booking.Start).Booking.ReminderMinutes,
            limits!.RequiresApproval && !currentUser.IsInRole(Roles.Admin),
            days);
    }

    // The usual time on each of the next days it could be booked.
    private static List<Slot> Slots(OfficeWeek office, BookingLimits limits, TimeOnly from, TimeOnly to, DateTime now)
    {
        var today = office.DateOf(now);
        var slots = new List<Slot>();
        for (var ahead = 0; ahead <= DaysLookedAhead && slots.Count < DaysShown; ahead++)
        {
            var date = today.AddDays(ahead);
            if (!office.IsWorkday(date.DayOfWeek))
            {
                continue;
            }

            var start = office.Zone.LocalToUtc(date.ToDateTime(from));
            var end = office.Zone.LocalToUtc(date.ToDateTime(to));
            if (start <= now)
            {
                start = NextQuarter(now);
            }

            if (end - start >= MinLeftToday && !limits.TimeProblems(start, end, now).Any())
            {
                slots.Add(new Slot(date, start, end));
            }
        }

        return slots;
    }

    // Each day as the caller would find it: their own desk then, if they have one; otherwise
    // whether the usual desk is free, and if not, the best that is - one they've starred first
    // (ADR-0051), then one on the same floor, then by name.
    private async Task<IReadOnlyList<UsualDeskDayDto>> DaysAsync(
        Guid me, DeskRow desk, IReadOnlyList<Slot> slots, CancellationToken cancellationToken)
    {
        var from = slots[0].Start;
        var to = slots.Max(s => s.End);
        var desks = await db.Resources
            .AsNoTracking()
            .UsableBy(currentUser)
            .Where(r => r.ResourceTypeId == ResourceTypeIds.Desk && r.Status == ResourceStatus.Active && r.Id != desk.Id)
            .Select(r => new DeskRow(r.Id, r.Name, r.Location, r.Status))
            .ToListAsync(cancellationToken);
        var taken = (await db.Reservations
                .AsNoTracking()
                .Where(r => r.Resource.ResourceTypeId == ResourceTypeIds.Desk)
                .Where(ReservationOverlap.TakenOverlapping(from, to))
                .Select(r => new { r.ResourceId, r.UserId, r.StartDateTime, r.EndDateTime, r.Resource.Name, r.Resource.Location })
                .ToListAsync(cancellationToken))
            .Select(r => new TakenDesk(
                r.ResourceId, r.UserId, r.StartDateTime.AsUtc(), r.EndDateTime.AsUtc(), new DeskOptionDto(r.ResourceId, r.Name, r.Location)))
            .ToList();
        var blocked = (await db.ResourceBlocks
                .AsNoTracking()
                .Where(b => b.Resource.ResourceTypeId == ResourceTypeIds.Desk)
                .Where(ResourceBlockOverlap.Overlapping(from, to))
                .Select(b => new { b.ResourceId, b.StartDateTime, b.EndDateTime })
                .ToListAsync(cancellationToken))
            .Select(b => (b.ResourceId, Start: b.StartDateTime.AsUtc(), End: b.EndDateTime.AsUtc()))
            .ToList();
        var starred = (await db.FavoriteResources
                .AsNoTracking()
                .Where(f => f.UserId == me)
                .Select(f => f.ResourceId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        bool TakenThen(Guid id, Slot slot) =>
            taken.Any(t => t.ResourceId == id && ReservationOverlap.Overlaps(t.Start, t.End, slot.Start, slot.End));
        bool BlockedThen(Guid id, Slot slot) =>
            blocked.Any(b => b.ResourceId == id && ReservationOverlap.Overlaps(b.Start, b.End, slot.Start, slot.End));

        return slots
            .Select(slot =>
            {
                var mine = taken
                    .Where(t => t.UserId == me && ReservationOverlap.Overlaps(t.Start, t.End, slot.Start, slot.End))
                    .OrderBy(t => t.ResourceId == desk.Id ? 0 : 1)
                    .ThenBy(t => t.Start)
                    .FirstOrDefault();
                if (mine is not null)
                {
                    return new UsualDeskDayDto(slot.Date, slot.Start, slot.End, UsualDeskDayState.Booked, mine.Desk, null);
                }

                var state = desk.Status != ResourceStatus.Active ? UsualDeskDayState.OutOfUse
                    : BlockedThen(desk.Id, slot) ? UsualDeskDayState.Blocked
                    : TakenThen(desk.Id, slot) ? UsualDeskDayState.Taken
                    : UsualDeskDayState.Free;
                var instead = state == UsualDeskDayState.Free
                    ? null
                    : desks
                        .Where(d => !TakenThen(d.Id, slot) && !BlockedThen(d.Id, slot))
                        .OrderBy(d => starred.Contains(d.Id) ? 0 : 1)
                        .ThenBy(d => string.Equals(d.Location, desk.Location, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(d => new DeskOptionDto(d.Id, d.Name, d.Location))
                        .FirstOrDefault();
                return new UsualDeskDayDto(slot.Date, slot.Start, slot.End, state, null, instead);
            })
            .ToList();
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(utc.AsUtc(), zone);

    // The first quarter hour after `instant`: a time anyone would pick, and still ahead a while.
    private static DateTime NextQuarter(DateTime instant) =>
        new((instant.Ticks / Quarter.Ticks + 1) * Quarter.Ticks, DateTimeKind.Utc);

    private sealed record PastBooking(Guid ResourceId, DateTime Start, DateTime End, int? ReminderMinutes);

    private sealed record DeskRow(Guid Id, string Name, string Location, ResourceStatus Status);

    private sealed record TakenDesk(Guid ResourceId, Guid UserId, DateTime Start, DateTime End, DeskOptionDto Desk);

    private sealed record Slot(DateOnly Date, DateTime Start, DateTime End);
}
