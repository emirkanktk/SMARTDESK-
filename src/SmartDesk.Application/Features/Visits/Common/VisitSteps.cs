using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Common;

// Finding a visit for whoever may act on it, and what its day's steps do (ADR-0069): its host or
// an Admin, signed in, or the visitor with their own link.
public sealed class VisitSteps(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    IInboxNotifier notifier,
    TimeProvider timeProvider)
{
    // The visit, for its host or an Admin: 404 when there's none, 403 when it's someone else's.
    public async Task<Visit> FindForHostAsync(Guid visitId, CancellationToken cancellationToken)
    {
        var caller = currentUser.UserId ?? throw new UnauthorizedException();
        var visit = await db.Visits.SingleOrDefaultAsync(v => v.Id == visitId, cancellationToken)
            ?? throw new NotFoundException(nameof(Visit), visitId);
        if (visit.HostUserId != caller && !currentUser.IsInRole(Roles.Admin))
        {
            throw new ForbiddenAccessException(Messages.Visit_NotYours);
        }

        return visit;
    }

    // The visit a visitor's link is for: a token that isn't its link's is a 404, as a visit that's
    // gone, so the link tells nobody else anything.
    public async Task<Visit> FindForVisitorAsync(Guid visitId, string? token, CancellationToken cancellationToken)
    {
        var hash = VisitRules.IsWellFormed(token) ? VisitRules.HashToken(token!) : null;
        var visit = hash is null
            ? null
            : await db.Visits.SingleOrDefaultAsync(v => v.Id == visitId && v.TokenHash == hash, cancellationToken);
        return visit ?? throw new NotFoundException(nameof(Visit), visitId);
    }

    // Records a step and saves it. `by` is who says so: the host or an Admin, or null for the
    // visitor's own link. An arrival tells the host, in their inbox and on their phone, unless
    // they said so themselves. A step taken already changes nothing, so a second tap, or reception
    // and the visitor at once, tell the host once.
    public async Task RecordAsync(Visit visit, VisitStep step, Guid? by, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (step == VisitStep.Left)
        {
            if (visit.LeftAt is not null)
            {
                return;
            }

            if (visit.ArrivedAt is null)
            {
                throw new ConflictException(Messages.Visit_NotArrived) { Code = ConflictCodes.VisitNotArrived };
            }

            visit.LeftAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (visit.ArrivedAt is not null)
        {
            return;
        }

        // Only the first to say so writes the arrival, and the message with it.
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        var first = await db.Visits
            .Where(v => v.Id == visit.Id && v.ArrivedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.ArrivedAt, now), cancellationToken);
        if (first == 0)
        {
            visit.ArrivedAt = await db.Visits.Where(v => v.Id == visit.Id).Select(v => v.ArrivedAt).SingleAsync(cancellationToken);
            return;
        }

        visit.ArrivedAt = now;
        InboxMessage? message = null;
        if (by != visit.HostUserId)
        {
            message = new InboxMessage
            {
                Id = Guid.CreateVersion7(),
                RecipientId = visit.HostUserId,
                Kind = InboxMessageKind.VisitorArrived,
                SenderId = by,
                ResourceName = visit.VisitorName,
                StartDateTime = now,
                EndDateTime = now,
                Note = visit.VisitorCompany,
                CreatedAt = now,
            };
            db.InboxMessages.Add(message);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (message is not null)
        {
            var sender = by is { } id ? (await identityService.GetDisplayNamesAsync([id], cancellationToken)).GetValueOrDefault(id) : null;
            await notifier.MessagesSentAsync([InboxMessageDto.From(message) with { SenderName = sender }], cancellationToken);
        }
    }
}
