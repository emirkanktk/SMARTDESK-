using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Meetings.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.ClosedDays.Common;

// Closing the office for days (ADR-0071), and what that does to the bookings they run into: one
// that starts before the office shuts is cut short to end when it does, one that starts after
// is cancelled, and everyone on them is told why. Only what's still to come: a booking that has
// ended stays as it was, and one under way ends now. The plan the Admin's screen shows and the
// closing itself are worked out here, so they can't disagree.
public sealed class OfficeClosing(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    IReservationNotifier notifier,
    MeetingInvitations inbox,
    TimeProvider timeProvider)
{
    // A booking made between looking for the bookings and locking the resources means looking
    // again; this many times, then the usual 409.
    private const int Attempts = 3;

    // The office's today, on its own calendar.
    public Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => OfficeWeeks.TodayAsync(db, Now, cancellationToken);

    // A day that can be closed: from today, for a closing that can't wait, to
    // ClosedDayRules.MaxDaysAhead on. 400 on Date otherwise.
    public static void EnsureCanClose(DateOnly date, DateOnly today)
    {
        if (date < today)
        {
            throw new ValidationException([new ValidationFailure(DateProperty, Messages.ClosedDays_InPast)]);
        }

        if (date > today.AddDays(ClosedDayRules.MaxDaysAhead))
        {
            throw new ValidationException([new ValidationFailure(
                DateProperty, string.Format(Messages.ClosedDays_TooFarAhead, ClosedDayRules.MaxDaysAhead))]);
        }
    }

    private const string DateProperty = nameof(ClosedDay.Date);

    // Each booking closing the days would cancel or cut short, earliest first.
    public async Task<IReadOnlyList<ClosedDayBookingDto>> PlanAsync(IReadOnlyCollection<ClosedDay> days, CancellationToken cancellationToken)
    {
        var office = await OfficeAsync(days, cancellationToken);
        var now = Now;
        var bookings = await BookingsAsync(office, now, tracked: false, cancellationToken);
        if (bookings.Count == 0)
        {
            return [];
        }

        var ids = bookings.Select(b => b.Id).ToList();
        var resourceIds = bookings.Select(b => b.ResourceId).Distinct().ToList();
        var resources = await NamesAsync(resourceIds, cancellationToken);
        var invited = await db.ReservationAttendees
            .AsNoTracking()
            .Where(a => ids.Contains(a.ReservationId))
            .GroupBy(a => a.ReservationId)
            .Select(g => new { ReservationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ReservationId, g => g.Count, cancellationToken);
        var names = await identityService.GetDisplayNamesAsync(bookings.Select(b => b.UserId).Distinct().ToList(), cancellationToken);

        return bookings
            .Select(b => new ClosedDayBookingDto(
                b.Id,
                b.ResourceId,
                resources.GetValueOrDefault(b.ResourceId, string.Empty),
                b.UserId,
                names.GetValueOrDefault(b.UserId),
                b.StartDateTime.AsUtc(),
                b.EndDateTime.AsUtc(),
                b.Status,
                1 + invited.GetValueOrDefault(b.Id),
                FateOf(b, office, now)!.EndsAt))
            .ToList();
    }

    // How many bookings closing each of the days would cancel or cut short: a booking two of
    // them run into counts for the first.
    public async Task<IReadOnlyDictionary<DateOnly, int>> CountByDayAsync(
        IReadOnlyCollection<ClosedDay> days, CancellationToken cancellationToken)
    {
        var office = await OfficeAsync(days, cancellationToken);
        var now = Now;
        return (await BookingsAsync(office, now, tracked: false, cancellationToken))
            .GroupBy(b => FateOf(b, office, now)!.Closure.Date)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    // Closes the office on the days, new rows the caller makes: 409 (closed-day-exists) when one
    // is closed already. With cancelReservations, the bookings they run into are cancelled or
    // cut short and everyone on them told; without, any is a 409 (closed-day-has-bookings) for
    // the Admin to look at first.
    public async Task CloseAsync(IReadOnlyList<ClosedDay> days, bool cancelReservations, CancellationToken cancellationToken)
    {
        var adminId = currentUser.UserId ?? throw new UnauthorizedException();
        for (var attempt = 1; ; attempt++)
        {
            if (await TryCloseAsync(days, cancelReservations, adminId, lastAttempt: attempt == Attempts, cancellationToken))
            {
                return;
            }
        }
    }

    // False when a booking slipped into the days before the resources were locked: then the
    // caller looks again.
    private async Task<bool> TryCloseAsync(
        IReadOnlyList<ClosedDay> days, bool cancelReservations, Guid adminId, bool lastAttempt, CancellationToken cancellationToken)
    {
        var office = await OfficeAsync(days, cancellationToken);
        var now = Now;

        // The bookings to end, locked before any resource, as every handler takes them
        // (IApplicationDbContext).
        var toLock = cancelReservations
            ? (await BookingsAsync(office, now, tracked: false, cancellationToken)).Select(b => b.Id).Order().ToList()
            : [];

        var ended = new List<Reservation>();
        var messages = new List<InboxMessage>();
        await using (var transaction = await db.BeginTransactionAsync(cancellationToken))
        {
            await db.LockReservationsAsync(toLock, cancellationToken);

            // Every resource's booking lock (ADR-0011): every way of booking takes its resource's
            // before it reads the closed days, so a booking for one of the days made meanwhile
            // either committed first - and is found below - or waits, and then sees them.
            var resourceIds = await db.Resources.AsNoTracking().Select(r => r.Id).ToListAsync(cancellationToken);
            await db.LockResourcesForBookingAsync(resourceIds, cancellationToken);

            var dates = days.Select(d => d.Date).ToList();
            var closedAlready = await db.ClosedDays
                .AsNoTracking()
                .Where(d => dates.Contains(d.Date))
                .OrderBy(d => d.Date)
                .Select(d => (DateOnly?)d.Date)
                .FirstOrDefaultAsync(cancellationToken);
            if (closedAlready is { } date)
            {
                throw new ConflictException(string.Format(Messages.ClosedDays_Exists, OfficeClosure.Day(date)))
                {
                    Code = ConflictCodes.ClosedDayExists,
                };
            }

            var bookings = await BookingsAsync(office, now, tracked: true, cancellationToken);

            // Booked after the look, before the locks, so not locked here.
            var bookedMeanwhile = bookings.Any(b => !toLock.Contains(b.Id));

            // Without being asked to, bookings aren't ended behind anyone's back: the Admin sees
            // them first (ADR-0015). Asked to, but bookings keep arriving: the same answer,
            // rather than looking forever.
            if (bookings.Count > 0 && (!cancelReservations || (bookedMeanwhile && lastAttempt)))
            {
                throw new ConflictException(string.Format(Messages.ClosedDays_HasBookings, bookings.Count))
                {
                    Code = ConflictCodes.ClosedDayHasBookings,
                };
            }

            if (bookedMeanwhile)
            {
                return false;
            }

            var places = await NamesAsync(bookings.Select(b => b.ResourceId).Distinct().ToList(), cancellationToken);
            foreach (var booking in bookings)
            {
                var fate = FateOf(booking, office, now)!;
                InboxMessageKind kind;
                if (fate.EndsAt is { } endsAt)
                {
                    booking.EndDateTime = endsAt;
                    kind = InboxMessageKind.ShortenedByClosedDay;
                }
                else
                {
                    booking.Status = ReservationStatus.Cancelled;
                    kind = InboxMessageKind.CancelledByClosedDay;
                }

                ended.Add(booking);
                messages.AddRange(await MessagesAsync(
                    kind, booking, places.GetValueOrDefault(booking.ResourceId, string.Empty), adminId, fate.Closure.Name, cancellationToken));
            }

            foreach (var day in days)
            {
                day.Id = Guid.CreateVersion7();
                day.CreatedByUserId = adminId;
                day.CreatedAt = now;
            }

            db.ClosedDays.AddRange(days);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // Committed: every screen shows the bookings as they are now and frees the cancelled
        // ones' slots, and the people on them get their message.
        if (ended.Count > 0)
        {
            var ids = ended.Select(r => r.Id).ToList();
            var dtos = await identityService.WithUserNamesAsync(
                await db.Reservations
                    .AsNoTracking()
                    .Where(r => ids.Contains(r.Id))
                    .Select(ReservationDto.Projection)
                    .ToListAsync(cancellationToken),
                cancellationToken);
            foreach (var dto in dtos)
            {
                if (dto.Status == ReservationStatus.Cancelled)
                {
                    await notifier.ReservationCancelledAsync(dto, cancellationToken);
                }
                else
                {
                    await notifier.ReservationUpdatedAsync(dto, cancellationToken);
                }
            }

            await inbox.SendAsync(messages, cancellationToken);
        }

        return true;
    }

    // What becomes of a booking: cut short to when the office shuts - now, if it's shut already -
    // when it starts before that, cancelled (EndsAt null) when it doesn't. Null for a booking
    // no closed day runs into from now on.
    private static Fate? FateOf(Reservation booking, OfficeWeek office, DateTime now)
    {
        var start = booking.StartDateTime.AsUtc();
        if (office.ClosureDuring(start > now ? start : now, booking.EndDateTime.AsUtc()) is not { } closure)
        {
            return null;
        }

        var shuts = office.Shut(closure).Start;
        var cut = shuts > now ? shuts : now;
        return new Fate(closure, start < cut ? cut : null);
    }

    private sealed record Fate(OfficeClosure Closure, DateTime? EndsAt);

    // The bookings - confirmed, or waiting for approval - the days run into from now on,
    // earliest first.
    private async Task<List<Reservation>> BookingsAsync(OfficeWeek office, DateTime now, bool tracked, CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, Reservation>();
        foreach (var closure in office.Closures.Values.OrderBy(c => c.Date))
        {
            var (start, end) = office.Shut(closure);
            start = start > now ? start : now;
            if (start >= end)
            {
                continue;
            }

            var query = db.Reservations.Where(ReservationOverlap.TakenOverlapping(start, end));
            foreach (var booking in await (tracked ? query : query.AsNoTracking()).ToListAsync(cancellationToken))
            {
                found.TryAdd(booking.Id, booking);
            }
        }

        return found.Values.OrderBy(b => b.StartDateTime).ThenBy(b => b.Id).ToList();
    }

    // The office's hours with only the days being closed: those already closed have done what
    // they do to bookings.
    private async Task<OfficeWeek> OfficeAsync(IEnumerable<ClosedDay> days, CancellationToken cancellationToken) =>
        OfficeWeek.Of(await db.OfficeHours.AsNoTracking().SingleAsync(cancellationToken), closedDays: days);

    private Task<Dictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken) =>
        db.Resources
            .AsNoTracking()
            .Where(r => resourceIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name })
            .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

    // To the booking's owner and everyone invited, with the closed day's name, from the Admin who
    // closed it - unless that's them.
    private async Task<IReadOnlyList<InboxMessage>> MessagesAsync(
        InboxMessageKind kind, Reservation reservation, string resourceName, Guid closedBy, string reason, CancellationToken cancellationToken)
    {
        var attendees = await db.ReservationAttendees
            .Where(a => a.ReservationId == reservation.Id)
            .Select(a => a.UserId)
            .ToListAsync(cancellationToken);
        var recipients = attendees.Prepend(reservation.UserId).Distinct().Where(id => id != closedBy).ToList();
        return recipients.Count == 0 ? [] : inbox.Write(kind, recipients, reservation, resourceName, closedBy, reason);
    }

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;
}
