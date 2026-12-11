using Microsoft.EntityFrameworkCore;
using Moq;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Tests.TestSupport;

// Closing the office for days (ADR-0071) in handler tests: what the closing ends is pushed
// nowhere unless a test passes the notifiers, and nobody's name is known unless it passes them.
public static class TestClosedDays
{
    public static OfficeClosing Closing(
        IApplicationDbContext db,
        ICurrentUserService user,
        TimeProvider clock,
        IReservationNotifier? notifier = null,
        IInboxNotifier? inbox = null,
        FakeIdentityService? names = null) =>
        new(
            db,
            user,
            names ?? new FakeIdentityService(),
            notifier ?? Mock.Of<IReservationNotifier>(),
            TestInvitations.For(db, user, notifier: inbox, clock: clock, identity: names),
            clock);

    // A closed day as if an Admin had closed it, bookings and all.
    public static async Task<ClosedDay> AddClosedDayAsync(
        this SqliteTestDatabase database, DateOnly date, string name = "Republic Day", TimeOnly? closesAt = null)
    {
        await using var context = database.CreateContext();
        var day = new ClosedDay { Id = Guid.NewGuid(), Date = date, Name = name, ClosesAt = closesAt, CreatedAt = DateTime.UtcNow };
        context.ClosedDays.Add(day);
        await context.SaveChangesAsync();
        return day;
    }

    // The office's hours, in another zone: UTC keeps a test's times as they read.
    public static async Task OfficeInAsync(this SqliteTestDatabase database, string zone)
    {
        await using var context = database.CreateContext();
        var office = await context.OfficeHours.SingleAsync();
        office.TimeZone = zone;
        await context.SaveChangesAsync();
    }
}
