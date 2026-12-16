using MediatR;
using SmartDesk.Application.Common.Models;

namespace SmartDesk.Application.Features.Accounts.Commands.ErasePersonalData;

// Erases who a former employee was (ADR-0074, KVKK art. 7): an Admin, for an account switched
// off already. What happened stays - past bookings, check-ins, problems reported, the history -
// under "Former user"; what said who they were, or was only theirs, goes for good.
public sealed record ErasePersonalDataCommand(Guid Id) : IRequest<UserAccount>;
