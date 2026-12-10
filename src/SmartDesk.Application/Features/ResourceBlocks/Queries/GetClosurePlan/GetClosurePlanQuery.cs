using MediatR;
using SmartDesk.Application.Features.ResourceBlocks.Common;

namespace SmartDesk.Application.Features.ResourceBlocks.Queries.GetClosurePlan;

// What closing a resource for [StartDateTime, EndDateTime) would do to its bookings (ADR-0070):
// each one in that time, with where it could move and where it would. For whoever may block the
// resource: an Admin, or the Manager of the one team it belongs to (enforced on the endpoint
// and in the handler). It holds nothing: the block's save checks the moves again.
public sealed record GetClosurePlanQuery(Guid ResourceId, DateTime StartDateTime, DateTime EndDateTime)
    : IRequest<ClosurePlanDto>;
