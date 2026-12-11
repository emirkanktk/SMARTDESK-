using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.ClosedDays.Commands.DeleteClosedDay;

// Opens the office again on a day it was closed (DELETE /api/closed-days/{id}, Admin, ADR-0071):
// it can be booked again from now on. The bookings its closing cancelled or cut short stay as
// they are - their people were told, and may have planned around it. The history keeps that it
// was closed.
public sealed record DeleteClosedDayCommand(Guid Id) : IRequest;

public sealed class DeleteClosedDayCommandHandler(IApplicationDbContext db) : IRequestHandler<DeleteClosedDayCommand>
{
    public async Task Handle(DeleteClosedDayCommand request, CancellationToken cancellationToken)
    {
        var day = await db.ClosedDays.SingleOrDefaultAsync(d => d.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException(nameof(ClosedDay), request.Id);
        db.ClosedDays.Remove(day);
        await db.SaveChangesAsync(cancellationToken);
    }
}
