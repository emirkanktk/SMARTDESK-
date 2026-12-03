using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Resources.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.WhosIn.Common;

// The bookings that bring people into the office (ADR-0063), for Who's in and the dashboard's
// week (ADR-0067) alike: confirmed ones - not cancelled or released, nor still waiting for an
// Admin's approval (ADR-0049) - on what the caller may use (ADR-0022), as on the dashboard,
// which already names who booked each. Each brings its owner, and whoever accepted the
// invitation to it.
internal static class OfficeBookings
{
    public static IQueryable<Reservation> Overlapping(
        IApplicationDbContext db,
        ICurrentUserService currentUser,
        DateTime from,
        DateTime to) =>
        db.Reservations
            .AsNoTracking()
            .OnUsableResources(currentUser)
            .Where(r => r.Status == ReservationStatus.Confirmed && r.StartDateTime < to && r.EndDateTime > from);
}
