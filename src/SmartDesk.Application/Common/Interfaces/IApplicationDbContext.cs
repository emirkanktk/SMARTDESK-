using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Common.Interfaces;

// What handlers see of the database. Implemented by SmartDeskDbContext in Infrastructure;
// Application depends on EF Core's abstractions (DbSet, LINQ) but never on Npgsql - see
// docs/DECISIONS.md, ADR-0009.
public interface IApplicationDbContext
{
    DbSet<ResourceType> ResourceTypes { get; }
    DbSet<Resource> Resources { get; }
    DbSet<ResourceFeature> ResourceFeatures { get; }
    DbSet<Reservation> Reservations { get; }
    DbSet<ResourceBlock> ResourceBlocks { get; }
    DbSet<ResourceTeam> ResourceTeams { get; }
    DbSet<ResourcePhoto> ResourcePhotos { get; }
    DbSet<FloorPlan> FloorPlans { get; }
    DbSet<ReservationAttendee> ReservationAttendees { get; }
    DbSet<InboxMessage> InboxMessages { get; }
    DbSet<ReservationSeries> ReservationSeries { get; }
    DbSet<IssueReport> IssueReports { get; }
    DbSet<IssueReportPhoto> IssueReportPhotos { get; }
    DbSet<WaitlistEntry> WaitlistEntries { get; }
    DbSet<OfficeHours> OfficeHours { get; }
    DbSet<ClosedDay> ClosedDays { get; }
    DbSet<CalendarFeed> CalendarFeeds { get; }
    DbSet<FavoriteResource> FavoriteResources { get; }
    DbSet<AuditEntry> AuditEntries { get; }
    DbSet<PushSubscription> PushSubscriptions { get; }
    DbSet<LobbyScreen> LobbyScreens { get; }
    DbSet<Announcement> Announcements { get; }
    DbSet<Visit> Visits { get; }
    DbSet<NotificationPreferences> NotificationPreferences { get; }
    DbSet<MorningSummaryDay> MorningSummaryDays { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    // Forgets every change not saved yet, e.g. after a save the database refused, so the next
    // save starts clean (ADR-0043).
    void DiscardChanges();

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

    // Must run inside a transaction. Locks the resource until that transaction ends, so
    // concurrent bookings of the same resource run one after another instead of racing
    // (ADR-0011). Bookings of different resources don't wait on each other.
    Task LockResourceForBookingAsync(Guid resourceId, CancellationToken cancellationToken = default);

    // The same lock on several resources at once, taken in the order of their ids, for a
    // transaction that books more than one: a block whose bookings move to other resources
    // (ADR-0070). Two such transactions then can't each wait for a resource the other holds.
    Task LockResourcesForBookingAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken = default);

    // Must run inside a transaction. Locks one reservation until that transaction ends, so an
    // update and a cancel of the same reservation can't interleave. A transaction takes these
    // locks first and its resource locks after them - one resource, or several at once in the
    // order of their ids - so locks can't cycle.
    Task LockReservationAsync(Guid reservationId, CancellationToken cancellationToken = default);

    // The same lock on several reservations at once, taken in the order of their ids, as a
    // transaction that locks them one by one takes them: closing the office for a day ends
    // every booking on it (ADR-0071).
    Task LockReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken = default);

    // Must run inside a transaction. Locks one person's bookings until that transaction ends,
    // so two of theirs can't both pass a limit on how many they may have (ADR-0046). Taken
    // after the locks above, never before them.
    Task LockBookerAsync(Guid userId, CancellationToken cancellationToken = default);
}
