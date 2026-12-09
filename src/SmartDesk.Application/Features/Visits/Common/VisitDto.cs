using System.Linq.Expressions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.Visits.Common;

// A visit as its host and reception see it (ADR-0069). HostName: whose guest it is, filled
// afterwards with WithHostsAsync where it's needed, since accounts live in Identity.
public sealed record VisitDto(
    Guid Id,
    Guid HostId,
    string VisitorName,
    string? VisitorCompany,
    DateTime ExpectedAt,
    string? Note,
    bool WelcomeOnLobby,
    DateTime CreatedAt,
    DateTime? ArrivedAt,
    DateTime? LeftAt)
{
    public string? HostName { get; init; }

    public static readonly Expression<Func<Visit, VisitDto>> Projection = v => new VisitDto(
        v.Id, v.HostUserId, v.VisitorName, v.VisitorCompany, v.ExpectedAt, v.Note, v.WelcomeOnLobby, v.CreatedAt, v.ArrivedAt, v.LeftAt);

    // For one just written, compiled once (after Projection, which it needs).
    private static readonly Func<Visit, VisitDto> Map = Projection.Compile();

    public static VisitDto From(Visit visit) => Map(visit);

    public static async Task<IReadOnlyList<VisitDto>> WithHostsAsync(
        IReadOnlyList<VisitDto> visits, IIdentityService identityService, CancellationToken cancellationToken)
    {
        if (visits.Count == 0)
        {
            return visits;
        }

        var names = await identityService.GetDisplayNamesAsync(visits.Select(v => v.HostId).Distinct().ToList(), cancellationToken);
        return visits.Select(v => v with { HostName = names.GetValueOrDefault(v.HostId) }).ToList();
    }
}

// A visit just registered, or given a new link, with the link to hand the visitor: shown this
// once, since only its hash is kept.
public sealed record NewVisitDto(VisitDto Visit, string Link);

// What a visitor's own link shows them (ADR-0069): their visit, whose guest they are, and whether
// they can say they've arrived now - from ArrivalOpensAt until ArrivalClosesAt, by the server's
// clock, Now. HostName is null once the host's account is gone.
public sealed record VisitInvitationDto(
    string VisitorName,
    string? VisitorCompany,
    string? HostName,
    DateTime ExpectedAt,
    string? Note,
    DateTime Now,
    DateTime ArrivalOpensAt,
    DateTime ArrivalClosesAt,
    DateTime? ArrivedAt,
    DateTime? LeftAt);
