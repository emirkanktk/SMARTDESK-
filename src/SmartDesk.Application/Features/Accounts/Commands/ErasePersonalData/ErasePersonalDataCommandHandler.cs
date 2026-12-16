using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Accounts.Common;
using SmartDesk.Application.Features.Audit.Common;
using SmartDesk.Application.Features.Meetings.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.Accounts.Commands.ErasePersonalData;

public sealed class ErasePersonalDataCommandHandler(
    IApplicationDbContext db,
    IUserAccounts accounts,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    IReservationNotifier notifier,
    MeetingInvitations invitations,
    TimeProvider timeProvider) : IRequestHandler<ErasePersonalDataCommand, UserAccount>
{
    // What the history's entries say that was theirs, by the name the history keeps rows under:
    // who they were, and what they wrote or was written about them on their bookings.
    private static readonly Dictionary<string, string[]> PersonalColumns = new()
    {
        [AuditEntityTypes.User] = ["FirstName", "LastName", "Email"],
        [AuditEntityTypes.Reservation] = [nameof(Reservation.Note), nameof(Reservation.DeclineReason)],
        [AuditEntityTypes.Attendee] = [nameof(ReservationAttendee.DeclineReason)],
        [AuditEntityTypes.Passkey] = [],
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<UserAccount> Handle(ErasePersonalDataCommand request, CancellationToken cancellationToken)
    {
        var adminId = currentUser.UserId ?? throw new UnauthorizedException();
        var account = await AccountAccess.RequireManageableAsync(accounts, currentUser, request.Id, cancellationToken);

        // Switched off first, which is also what keeps an Admin from erasing themselves: someone
        // who may still sign in isn't a former employee.
        if (account.Status != AccountStatus.Disabled)
        {
            throw new ConflictException(Messages.Accounts_EraseDisableFirst);
        }

        // Their team would be left with a manager nobody can name, so it goes somewhere first.
        if (account.TeamSize > 0)
        {
            throw new ConflictException(
                string.Format(Messages.Accounts_ManagerHasMembers, account.DisplayName, account.TeamSize));
        }

        var teamResources = await db.ResourceTeams.CountAsync(t => t.TeamId == account.Id, cancellationToken);
        if (teamResources > 0)
        {
            throw new ConflictException(
                string.Format(Messages.Accounts_ManagerHasResources, account.DisplayName, teamResources));
        }

        var id = account.Id;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Their bookings still to come, and the meetings still to come they're invited to: locked
        // before anything else, as every handler takes them (IApplicationDbContext). A disabled
        // account can't book, so nothing joins them meanwhile.
        var toLock = await db.Reservations
            .AsNoTracking()
            .Where(r => r.EndDateTime > now
                && (r.UserId == id || db.ReservationAttendees.Any(a => a.ReservationId == r.Id && a.UserId == id)))
            .Select(r => r.Id)
            .Order()
            .ToListAsync(cancellationToken);

        var cancelled = new List<Guid>();
        var left = new List<Guid>();
        var messages = new List<InboxMessage>();
        await using (var transaction = await db.BeginTransactionAsync(cancellationToken))
        {
            await db.LockReservationsAsync(toLock, cancellationToken);

            if (!await accounts.EraseAsync(id, now, cancellationToken))
            {
                // Switched back on, or erased, since it was read.
                throw new ConflictException(Messages.Accounts_EraseDisableFirst);
            }

            // Their places in waiting lists go before any booking of theirs is cancelled, so the
            // time it frees isn't offered back to them.
            await db.WaitlistEntries.Where(w => w.UserId == id).ExecuteDeleteAsync(cancellationToken);

            // Nobody will come to these: the people invited are told, from the Admin, and the time
            // goes to whoever is waiting for it (ADR-0043).
            var bookings = await db.Reservations
                .Where(r => r.UserId == id && r.EndDateTime > now && r.Status != ReservationStatus.Cancelled)
                .ToListAsync(cancellationToken);
            foreach (var booking in bookings)
            {
                booking.Status = ReservationStatus.Cancelled;

                // Cleared first, so the messages don't carry it.
                booking.Note = null;
                booking.DeclineReason = null;
                messages.AddRange(await invitations.WriteCancellationAsync(booking, adminId, cancellationToken));
                cancelled.Add(booking.Id);
            }

            // Off the lists of meetings still to come; the ones that have ended keep them.
            var invited = await db.ReservationAttendees
                .Where(a => a.UserId == id && a.Reservation.EndDateTime > now)
                .ToListAsync(cancellationToken);
            db.ReservationAttendees.RemoveRange(invited);
            left.AddRange(invited.Select(a => a.ReservationId).Except(cancelled));

            await db.SaveChangesAsync(cancellationToken);

            // What only they used.
            await db.PushSubscriptions.Where(s => s.UserId == id).ExecuteDeleteAsync(cancellationToken);
            await db.CalendarFeeds.Where(f => f.UserId == id).ExecuteDeleteAsync(cancellationToken);
            await db.NotificationPreferences.Where(p => p.UserId == id).ExecuteDeleteAsync(cancellationToken);
            await db.FavoriteResources.Where(f => f.UserId == id).ExecuteDeleteAsync(cancellationToken);
            await db.InboxMessages.Where(m => m.RecipientId == id).ExecuteDeleteAsync(cancellationToken);

            // Visitors they were expecting who haven't come: someone else's name, kept for a visit
            // that won't happen now (ADR-0069).
            await db.Visits.Where(v => v.HostUserId == id && v.ArrivedAt == null).ExecuteDeleteAsync(cancellationToken);

            // What they wrote, or was written about them, wherever it stays: their bookings' notes
            // and the reasons theirs were declined, why they couldn't come to a meeting, the notes
            // copied into the messages about their meetings, and their visitors' notes.
            await db.Reservations
                .Where(r => r.UserId == id && (r.Note != null || r.DeclineReason != null))
                .ExecuteUpdateAsync(
                    set => set.SetProperty(r => r.Note, (string?)null).SetProperty(r => r.DeclineReason, (string?)null),
                    cancellationToken);
            await db.ReservationAttendees
                .Where(a => a.UserId == id && a.DeclineReason != null)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.DeclineReason, (string?)null), cancellationToken);
            await db.InboxMessages
                .Where(m => m.SenderId == id && (m.Note != null || m.Reason != null))
                .ExecuteUpdateAsync(
                    set => set.SetProperty(m => m.Note, (string?)null).SetProperty(m => m.Reason, (string?)null),
                    cancellationToken);
            await db.InboxMessages
                .Where(m => m.Note != null && db.Reservations.Any(r => r.Id == m.ReservationId && r.UserId == id))
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.Note, (string?)null), cancellationToken);
            await db.Visits
                .Where(v => v.HostUserId == id && v.Note != null)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.Note, (string?)null), cancellationToken);

            await ScrubHistoryAsync(id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // Committed: every screen shows their bookings cancelled and frees the time, the meetings
        // they've left without them, and the people invited get their message.
        var changed = cancelled.Concat(left).ToList();
        if (changed.Count > 0)
        {
            var dtos = await identityService.WithUserNamesAsync(
                await db.Reservations
                    .AsNoTracking()
                    .Where(r => changed.Contains(r.Id))
                    .Select(ReservationDto.Projection)
                    .ToListAsync(cancellationToken),
                cancellationToken);
            foreach (var dto in dtos)
            {
                if (cancelled.Contains(dto.Id))
                {
                    await notifier.ReservationCancelledAsync(dto, cancellationToken);
                }
                else if (dto.Status != ReservationStatus.Cancelled)
                {
                    await notifier.ReservationUpdatedAsync(dto, cancellationToken);
                }
            }

            await invitations.SendAsync(messages, cancellationToken);
        }

        return await accounts.FindAsync(id, cancellationToken) ?? throw new NotFoundException("Account", id);
    }

    // The history keeps what happened, not who they were (amends ADR-0052): their name and email
    // in their account's entries, the names they gave their passkeys, and the notes and reasons
    // in the entries of their bookings and invitations become "***", as a secret's value does.
    private async Task ScrubHistoryAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = id.ToString();
        var invitation = "|" + account;
        var bookings = (await db.Reservations
                .AsNoTracking()
                .Where(r => r.UserId == id)
                .Select(r => r.Id)
                .ToListAsync(cancellationToken))
            .Select(b => b.ToString())
            .ToList();

        // A passkey's entries are under its credential id; whose it was is in their changes.
        var entries = await db.AuditEntries
            .Where(e => (e.EntityType == AuditEntityTypes.User && e.EntityId == account)
                || e.EntityType == AuditEntityTypes.Passkey
                || (e.EntityType == AuditEntityTypes.Reservation && bookings.Contains(e.EntityId))
                || (e.EntityType == AuditEntityTypes.Attendee && e.EntityId.EndsWith(invitation)))
            .ToListAsync(cancellationToken);

        foreach (var entry in entries)
        {
            var changes = JsonSerializer.Deserialize<List<AuditChange>>(entry.Changes, Json) ?? [];
            if (entry.EntityType == AuditEntityTypes.Passkey && !changes.Any(c => c.Old == account || c.New == account))
            {
                continue;
            }

            // Their account's label is their name; a passkey's, the name they gave it.
            if (entry.EntityType is AuditEntityTypes.User or AuditEntityTypes.Passkey)
            {
                entry.Label = null;
            }

            var columns = PersonalColumns[entry.EntityType];
            if (changes.Any(c => columns.Contains(c.Property) && (Personal(c.Old) || Personal(c.New))))
            {
                entry.Changes = JsonSerializer.Serialize(
                    changes.Select(c => columns.Contains(c.Property) ? c with { Old = Scrubbed(c.Old), New = Scrubbed(c.New) } : c),
                    Json);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool Personal(string? value) => !string.IsNullOrEmpty(value) && value != "***";

    private static string? Scrubbed(string? value) => Personal(value) ? "***" : value;
}
