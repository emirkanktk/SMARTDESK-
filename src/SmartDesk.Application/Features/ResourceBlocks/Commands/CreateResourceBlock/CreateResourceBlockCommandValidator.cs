using FluentValidation;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Features.ResourceBlocks.Common;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.ResourceBlocks.Commands.CreateResourceBlock;

public sealed class CreateResourceBlockCommandValidator : AbstractValidator<CreateResourceBlockCommand>
{
    public CreateResourceBlockCommandValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.ResourceId).NotEmpty();

        // Blocking the past would change nothing; same grace as a reservation's start.
        RuleFor(x => x.StartDateTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(start => start.AsUtc() >= timeProvider.GetUtcNow().UtcDateTime - ReservationRules.PastStartGrace)
            .WithMessage(_ => Messages.Blocks_StartInPast);

        RuleFor(x => x.EndDateTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must((command, end) => end.AsUtc() > command.StartDateTime.AsUtc())
            .WithMessage(_ => Messages.Validation_EndAfterStart)
            .Must((command, end) => end.AsUtc() - command.StartDateTime.AsUtc() <= ResourceBlockRules.MaxDuration)
            .WithMessage(_ => string.Format(Messages.Blocks_MaxDuration, ResourceBlockRules.MaxDuration.TotalDays));

        RuleFor(x => x.Reason).NotEmpty().MaximumLength(ResourceBlockRules.MaxReasonLength);

        // Each booking goes to one place, and not to the resource being closed (ADR-0070).
        RuleFor(x => x.Moves)
            .Must(moves => moves!.Count <= ResourceBlockRules.MaxMoves)
            .WithMessage(_ => string.Format(Messages.Blocks_TooManyMoves, ResourceBlockRules.MaxMoves))
            .Must(moves => moves!.Select(m => m.ReservationId).Distinct().Count() == moves!.Count)
            .WithMessage(_ => Messages.Blocks_MoveTwice)
            .When(x => x.Moves is not null);
        RuleForEach(x => x.Moves).ChildRules(move =>
        {
            move.RuleFor(m => m.ReservationId).NotEmpty();
            move.RuleFor(m => m.ResourceId).NotEmpty();
        });
        RuleForEach(x => x.Moves)
            .Must((command, move) => move.ResourceId != command.ResourceId)
            .WithMessage(_ => Messages.Blocks_MoveToClosed);
    }
}
