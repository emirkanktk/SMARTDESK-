using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Commands.CreateVisit;

// Registers a visitor (POST /api/visits, anyone signed in, ADR-0069), as the caller's guest:
// expected at ExpectedAt - from an hour ago, for someone already at the door, to
// VisitRules.MaxDaysAhead on - with a note for them if there's one. The answer has the link to
// hand them, shown this once.
public sealed record CreateVisitCommand(
    string VisitorName,
    string? VisitorCompany,
    DateTime ExpectedAt,
    string? Note,
    bool WelcomeOnLobby) : IRequest<NewVisitDto>;

public sealed class CreateVisitCommandValidator : AbstractValidator<CreateVisitCommand>
{
    public CreateVisitCommandValidator()
    {
        RuleFor(x => x.VisitorName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(VisitRules.MaxNameLength)
            .Must(name => !name.Any(char.IsControl)).WithMessage(_ => Messages.Validation_NoControlCharacters);
        RuleFor(x => x.VisitorCompany)
            .MaximumLength(VisitRules.MaxCompanyLength)
            .Must(company => company is null || !company.Any(char.IsControl))
            .WithMessage(_ => Messages.Validation_NoControlCharacters);
        // Lines are kept: directions take a few.
        RuleFor(x => x.Note)
            .MaximumLength(VisitRules.MaxNoteLength)
            .Must(note => note is null || !note.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            .WithMessage(_ => Messages.Validation_NoControlCharacters);
    }
}

public sealed class CreateVisitCommandHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IFrontendLinks links,
    TimeProvider timeProvider) : IRequestHandler<CreateVisitCommand, NewVisitDto>
{
    public async Task<NewVisitDto> Handle(CreateVisitCommand request, CancellationToken cancellationToken)
    {
        var host = currentUser.UserId ?? throw new UnauthorizedException();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expectedAt = request.ExpectedAt.Kind == DateTimeKind.Local
            ? request.ExpectedAt.ToUniversalTime()
            : DateTime.SpecifyKind(request.ExpectedAt, DateTimeKind.Utc);
        if (expectedAt < now - VisitRules.RegisteredLate)
        {
            throw new ValidationException([new ValidationFailure(nameof(request.ExpectedAt), Messages.Visit_InPast)]);
        }

        if (expectedAt > now.AddDays(VisitRules.MaxDaysAhead))
        {
            throw new ValidationException([new ValidationFailure(
                nameof(request.ExpectedAt), string.Format(Messages.Visit_TooFarAhead, VisitRules.MaxDaysAhead))]);
        }

        // Not while the office is shut for a closed day (ADR-0071): nobody would be there.
        var office = await OfficeWeeks.ForBookingAsync(db, now, cancellationToken);
        if (office.ClosureDuring(expectedAt, expectedAt.AddTicks(1)) is { } closure)
        {
            throw new ValidationException([new ValidationFailure(nameof(request.ExpectedAt), closure.Refusal)]);
        }

        // Still to come: not left, and its visitor still able to say they've arrived.
        var arrivalsClosedBefore = now - VisitRules.ArrivalClosesAfter;
        var upcoming = await db.Visits.CountAsync(
            v => v.HostUserId == host && v.LeftAt == null && v.ExpectedAt > arrivalsClosedBefore, cancellationToken);
        if (upcoming >= VisitRules.MaxUpcomingPerHost)
        {
            throw new ConflictException(string.Format(Messages.Visit_Full, VisitRules.MaxUpcomingPerHost))
            {
                Code = ConflictCodes.VisitsFull,
            };
        }

        var token = VisitRules.NewToken();
        var visit = new Visit
        {
            Id = Guid.CreateVersion7(),
            HostUserId = host,
            VisitorName = request.VisitorName.Trim(),
            VisitorCompany = string.IsNullOrWhiteSpace(request.VisitorCompany) ? null : request.VisitorCompany.Trim(),
            ExpectedAt = expectedAt,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            WelcomeOnLobby = request.WelcomeOnLobby,
            TokenHash = VisitRules.HashToken(token),
            CreatedAt = now,
        };
        db.Visits.Add(visit);
        await db.SaveChangesAsync(cancellationToken);

        return new NewVisitDto(VisitDto.From(visit), links.Visit(visit.Id, token));
    }
}
