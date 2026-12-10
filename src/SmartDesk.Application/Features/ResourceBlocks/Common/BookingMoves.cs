using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Resources.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.ResourceBlocks.Common;

// Where the bookings a block takes could go instead of being cancelled (ADR-0070): another
// resource of the same kind, Active, free and unblocked for the booking's whole time, big
// enough for its owner and everyone invited, one they all may use, and one whoever closes it
// may book. The plan the closing screens show and the check the block's save makes of the
// moves it's asked for are both worked out here, so they can't disagree.
//
// Best first: the fewest of the closed resource's features missing, then on the same floor,
// then as for a booking's suggestions (ADR-0042) - those at least as big as the closed one,
// the smallest first, then the smaller ones, the biggest first.
public sealed class BookingMoves(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IUserAccounts accounts,
    TimeProvider timeProvider)
{
    // A few to choose from in a list, not a list to read through.
    public const int MaxOptions = 6;

    // Each booking in [start, end) on the closed resource, earliest first, with the places it
    // could go and the one it goes to: its best, or for a date of a repeating booking, where its
    // earlier dates went, when that's free. No two of them want one place at the same time: a
    // resource's bookings never overlap (ADR-0011). A booking under way goes nowhere: its start
    // is history (ADR-0013). Names are left for the caller to fill in.
    public async Task<IReadOnlyList<PlannedBookingDto>> PlanAsync(
        ClosedResource closed, DateTime start, DateTime end, CancellationToken cancellationToken)
    {
        var reservations = await db.Reservations
            .AsNoTracking()
            .Where(r => r.ResourceId == closed.Id)
            .Where(ReservationOverlap.TakenOverlapping(start, end))
            .OrderBy(r => r.StartDateTime)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);
        if (reservations.Count == 0)
        {
            return [];
        }

        var bookings = await BookingsAsync(reservations, cancellationToken);
        var places = await PlacesAsync(closed, null, cancellationToken);
        var busy = await BusyAsync(places, bookings, cancellationToken);
        var people = new PeopleCache(accounts);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var seriesPlaces = new Dictionary<Guid, Guid>();
        var plan = new List<PlannedBookingDto>();
        foreach (var booking in bookings)
        {
            var underWay = booking.Start <= now;
            var fits = new List<Place>();
            if (!underWay)
            {
                foreach (var place in places)
                {
                    if (Free(place, booking, busy) && await FitsAsync(place, booking, people, cancellationToken))
                    {
                        fits.Add(place);
                    }
                }
            }

            // The dates of a repeating booking stay together where they can.
            var preferred = booking.SeriesId is { } seriesId && seriesPlaces.TryGetValue(seriesId, out var seriesPlace)
                ? fits.Where(p => p.Id == seriesPlace)
                : [];
            var moveTo = preferred.Concat(fits).FirstOrDefault();
            if (moveTo is not null && booking.SeriesId is { } series)
            {
                seriesPlaces.TryAdd(series, moveTo.Id);
            }

            var options = fits.Take(MaxOptions).ToList();
            if (moveTo is not null && !options.Contains(moveTo))
            {
                options.Add(moveTo);
            }

            plan.Add(new PlannedBookingDto(
                booking.Reservation.Id,
                booking.Reservation.UserId,
                null,
                booking.Start,
                booking.End,
                booking.Reservation.Status,
                booking.Reservation.Note,
                booking.People,
                underWay,
                moveTo?.Id,
                options.Select(p => new MoveOptionDto(p.Id, p.Name, p.Capacity, p.Location, Missing(closed, p))).ToList()));
        }

        return plan;
    }

    // Under the block's locks (ADR-0011): each move asked for can be made now, or a 409 naming
    // the place that can't take it. `moves` pairs a booking on the closed resource with where it
    // goes. A place the caller may not use isn't there for them (404), as everywhere (ADR-0022).
    public async Task<IReadOnlyList<MovedBooking>> CheckAsync(
        ClosedResource closed, IReadOnlyList<(Reservation Booking, Guid PlaceId)> moves, CancellationToken cancellationToken)
    {
        if (moves.Count == 0)
        {
            return [];
        }

        var bookings = await BookingsAsync(moves.Select(m => m.Booking).ToList(), cancellationToken);
        var wanted = moves.Select(m => m.PlaceId).Distinct().ToList();
        var places = await PlacesAsync(closed, wanted, cancellationToken);
        var busy = await BusyAsync(places, bookings, cancellationToken);
        var people = new PeopleCache(accounts);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var visible = await db.Resources
            .AsNoTracking()
            .UsableBy(currentUser)
            .Where(r => wanted.Contains(r.Id))
            .Select(r => new { r.Id, r.Name })
            .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var moved = new List<MovedBooking>();
        foreach (var (reservation, placeId) in moves.OrderBy(m => m.Booking.StartDateTime).ThenBy(m => m.Booking.Id))
        {
            if (!visible.TryGetValue(placeId, out var placeName))
            {
                throw new NotFoundException(nameof(Resource), placeId);
            }

            var booking = bookings.Single(b => b.Reservation.Id == reservation.Id);
            var place = places.FirstOrDefault(p => p.Id == placeId);
            var fits = place is not null
                && booking.Start > now
                && Free(place, booking, busy)
                && await FitsAsync(place, booking, people, cancellationToken);
            if (!fits)
            {
                throw new ConflictException(string.Format(Messages.Blocks_MoveUnavailable, placeName))
                {
                    Code = ConflictCodes.BlockMoveUnavailable,
                };
            }

            moved.Add(new MovedBooking(reservation, place!.Id, place.Name, place.CheckInRequired));
        }

        return moved;
    }

    // With who's on each: the owner and everyone invited.
    private async Task<IReadOnlyList<Booking>> BookingsAsync(IReadOnlyList<Reservation> reservations, CancellationToken cancellationToken)
    {
        var ids = reservations.Select(r => r.Id).ToList();
        var invited = (await db.ReservationAttendees
                .AsNoTracking()
                .Where(a => ids.Contains(a.ReservationId))
                .Select(a => new { a.ReservationId, a.UserId })
                .ToListAsync(cancellationToken))
            .ToLookup(a => a.ReservationId, a => a.UserId);
        return reservations
            .Select(r => new Booking(r, invited[r.Id].Where(id => id != r.UserId).Distinct().ToList()))
            .ToList();
    }

    // The places like the closed resource that the caller may book, best first; or of those,
    // only the ones asked for.
    private async Task<IReadOnlyList<Place>> PlacesAsync(
        ClosedResource closed, IReadOnlyList<Guid>? only, CancellationToken cancellationToken)
    {
        var query = db.Resources
            .AsNoTracking()
            .UsableBy(currentUser)
            .Where(r => r.Id != closed.Id && r.ResourceTypeId == closed.TypeId && r.Status == ResourceStatus.Active);
        if (only is not null)
        {
            query = query.Where(r => only.Contains(r.Id));
        }

        var places = await query
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Capacity,
                r.Location,
                r.CheckInRequired,
                Features = r.Features.Select(f => f.Name).ToList(),
                Teams = r.Teams.Select(t => t.TeamId).ToList(),
            })
            .ToListAsync(cancellationToken);
        return places
            .Select(r => new Place(r.Id, r.Name, r.Capacity, r.Location, r.CheckInRequired, r.Features, r.Teams))
            .OrderBy(p => Missing(closed, p).Count)
            .ThenBy(p => string.Equals(p.Location.Trim(), closed.Location.Trim(), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Capacity >= closed.Capacity ? 0 : 1)
            .ThenBy(p => p.Capacity >= closed.Capacity ? p.Capacity : -p.Capacity)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id)
            .ToList();
    }

    // What already holds each place while the bookings would be there: other bookings, and
    // blocked windows.
    private async Task<ILookup<Guid, (DateTime Start, DateTime End)>> BusyAsync(
        IReadOnlyList<Place> places, IReadOnlyList<Booking> bookings, CancellationToken cancellationToken)
    {
        if (places.Count == 0 || bookings.Count == 0)
        {
            return Array.Empty<(Guid, DateTime, DateTime)>().ToLookup(b => b.Item1, b => (b.Item2, b.Item3));
        }

        var ids = places.Select(p => p.Id).ToList();
        var from = bookings.Min(b => b.Start);
        var to = bookings.Max(b => b.End);
        var taken = await db.Reservations
            .AsNoTracking()
            .Where(r => ids.Contains(r.ResourceId))
            .Where(ReservationOverlap.TakenOverlapping(from, to))
            .Select(r => new { r.ResourceId, Start = r.StartDateTime, End = r.EndDateTime })
            .ToListAsync(cancellationToken);
        var blocked = await db.ResourceBlocks
            .AsNoTracking()
            .Where(b => ids.Contains(b.ResourceId))
            .Where(ResourceBlockOverlap.Overlapping(from, to))
            .Select(b => new { b.ResourceId, Start = b.StartDateTime, End = b.EndDateTime })
            .ToListAsync(cancellationToken);
        return taken.Concat(blocked).ToLookup(b => b.ResourceId, b => (b.Start, b.End));
    }

    private static bool Free(Place place, Booking booking, ILookup<Guid, (DateTime Start, DateTime End)> busy) =>
        !busy[place.Id].Any(b => ReservationOverlap.Overlaps(b.Start, b.End, booking.Start, booking.End));

    // Big enough for everyone on it, and one they all may use: another team's place isn't there
    // for them (ADR-0022), so they couldn't even open the booking.
    private static async Task<bool> FitsAsync(Place place, Booking booking, PeopleCache people, CancellationToken cancellationToken)
    {
        if (place.Capacity < booking.People)
        {
            return false;
        }

        if (place.Teams.Count == 0)
        {
            return true;
        }

        foreach (var id in booking.Invited.Prepend(booking.Reservation.UserId))
        {
            // Someone whose account is gone doesn't hold a booking back, as when one moves (ADR-0032).
            if (await people.FindAsync(id, cancellationToken) is { } person && !ResourceAccess.UsableBy(person, place.Teams))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string> Missing(ClosedResource closed, Place place) =>
        closed.Features
            .Where(feature => !place.Features.Contains(feature, StringComparer.OrdinalIgnoreCase))
            .ToList();

    private sealed record Booking(Reservation Reservation, IReadOnlyList<Guid> Invited)
    {
        public DateTime Start => Reservation.StartDateTime;
        public DateTime End => Reservation.EndDateTime;
        public Guid? SeriesId => Reservation.SeriesId;

        // The owner and everyone invited.
        public int People => 1 + Invited.Count;
    }

    private sealed record Place(
        Guid Id,
        string Name,
        int Capacity,
        string Location,
        bool CheckInRequired,
        IReadOnlyList<string> Features,
        IReadOnlyList<Guid> Teams);

    // Each account looked up once, however many bookings and places it's checked for.
    private sealed class PeopleCache(IUserAccounts accounts)
    {
        private readonly Dictionary<Guid, UserAccount?> _known = [];

        public async Task<UserAccount?> FindAsync(Guid id, CancellationToken cancellationToken)
        {
            if (!_known.TryGetValue(id, out var person))
            {
                _known[id] = person = await accounts.FindAsync(id, cancellationToken);
            }

            return person;
        }
    }
}

// A booking a block moves, and where to: the place's name for the messages, and whether its
// door asks for a check-in, which the booking takes on (ADR-0030).
public sealed record MovedBooking(Reservation Booking, Guid PlaceId, string PlaceName, bool CheckInRequired);
