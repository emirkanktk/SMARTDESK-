namespace SmartDesk.Domain.Entities;

// Someone from outside the office coming to see someone in it (ADR-0069). Their host registers
// them and hands them a link of their own - a QR code, or a message - that proves who they are
// to the API, kept only as its hash, as a lobby screen's (ADR-0064). With it the visitor says
// they've arrived, and their host is told; reception can say so instead. A visit goes, with the
// visitor's name, VisitRules.KeptFor after its time.
public class Visit
{
    public Guid Id { get; set; }

    // Whose guest they are, with no foreign key across the Identity boundary: the visit goes
    // with the account.
    public Guid HostUserId { get; set; }

    public string VisitorName { get; set; } = string.Empty;

    public string? VisitorCompany { get; set; }

    // When they're expected.
    public DateTime ExpectedAt { get; set; }

    // A few words for the visitor, shown on their invitation: where to come, whom to ask for.
    public string? Note { get; set; }

    // Whether the lobby screens greet them by their first name when they arrive, with their
    // host's (ADR-0064 shows no names otherwise): their host asks for it.
    public bool WelcomeOnLobby { get; set; }

    public string TokenHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime? ArrivedAt { get; set; }

    public DateTime? LeftAt { get; set; }
}
