using FluentValidation;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Features.ResourceBlocks.Common;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.ResourceBlocks.Queries.GetClosurePlan;

// The window as the block's own save takes it: a plan for a block that couldn't be made would
// answer nothing.
public sealed class GetClosurePlanQueryValidator : AbstractValidator<GetClosurePlanQuery>
{
    public GetClosurePlanQueryValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.ResourceId).NotEmpty();

        RuleFor(x => x.StartDateTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(start => start.AsUtc() >= timeProvider.GetUtcNow().UtcDateTime - ReservationRules.PastStartGrace)
            .WithMessage(_ => Messages.Blocks_StartInPast);

        RuleFor(x => x.EndDateTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must((query, end) => end.AsUtc() > query.StartDateTime.AsUtc())
            .WithMessage(_ => Messages.Validation_EndAfterStart)
            .Must((query, end) => end.AsUtc() - query.StartDateTime.AsUtc() <= ResourceBlockRules.MaxDuration)
            .WithMessage(_ => string.Format(Messages.Blocks_MaxDuration, ResourceBlockRules.MaxDuration.TotalDays));
    }
}
