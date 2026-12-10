using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.ResourceBlocks.Common;

// What closing a resource for a time would do to its bookings (ADR-0070): each one in that
// time, earliest first.
public sealed record ClosurePlanDto(IReadOnlyList<PlannedBookingDto> Bookings);

// A booking in the way of a block. MoveTo is the place it goes to unless someone chooses
// another of Options, which are the places it could go, best first; null when there's none,
// or when it's under way: then it's cancelled with the block. Two bookings of a plan never
// want one place at once: a resource's bookings never overlap (ADR-0011).
public sealed record PlannedBookingDto(
    Guid ReservationId,
    Guid UserId,
    string? UserDisplayName,
    DateTime StartDateTime,
    DateTime EndDateTime,
    ReservationStatus Status,
    string? Note,
    int People,
    bool UnderWay,
    Guid? MoveTo,
    IReadOnlyList<MoveOptionDto> Options);

// A place a booking could move to, and which of the closed resource's features it hasn't
// ("TV"), so whoever closes it sees what the people on it would miss.
public sealed record MoveOptionDto(Guid Id, string Name, int Capacity, string Location, IReadOnlyList<string> MissingFeatures);

// A booking to move with the block that takes it, and where (ADR-0070).
public sealed record BookingMove(Guid ReservationId, Guid ResourceId);

// The resource being closed, as moving its bookings needs it: what a place like it is.
public sealed record ClosedResource(Guid Id, string Name, Guid TypeId, int Capacity, string Location, IReadOnlyList<string> Features)
{
    // Loaded with its Features, which come in no particular order: in that of their names, so
    // what a place misses reads the same every time.
    public static ClosedResource Of(Resource resource) => new(
        resource.Id,
        resource.Name,
        resource.ResourceTypeId,
        resource.Capacity,
        resource.Location,
        resource.Features.Select(f => f.Name).Order(StringComparer.OrdinalIgnoreCase).ToList());
}
