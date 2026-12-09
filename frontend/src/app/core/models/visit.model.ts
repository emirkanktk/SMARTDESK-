// Shapes of the visitors' calls - see docs/API_CONTRACTS.md, Visitors (ADR-0069).

/** As the API takes them. */
export const VISITOR_NAME_MAX = 100;
export const VISITOR_COMPANY_MAX = 100;
export const VISIT_NOTE_MAX = 500;

/** A visit as its host, and reception, see it. */
export interface Visit {
  id: string;
  hostId: string;
  visitorName: string;
  visitorCompany: string | null;
  /** When they're expected; UTC ISO-8601. */
  expectedAt: string;
  /** A few words for the visitor, shown on their invitation. */
  note: string | null;
  /** The lobby screens greet them by first name when they arrive (ADR-0064). */
  welcomeOnLobby: boolean;
  createdAt: string;
  arrivedAt: string | null;
  leftAt: string | null;
  /** Whose guest they are: in reception's list only. */
  hostName?: string | null;
}

/** A visit just registered, or given a new link, with the link to hand the visitor: shown this once. */
export interface NewVisit {
  visit: Visit;
  link: string;
}

export interface VisitRequest {
  visitorName: string;
  visitorCompany: string | null;
  expectedAt: string;
  note: string | null;
  welcomeOnLobby: boolean;
}

/**
 * What a visitor's own link shows them, asked with its token and nobody signed in. They can say
 * they've arrived from arrivalOpensAt until arrivalClosesAt, by the server's clock, now.
 */
export interface VisitInvitation {
  visitorName: string;
  visitorCompany: string | null;
  /** Whose guest they are; null once that account is gone. */
  hostName: string | null;
  expectedAt: string;
  note: string | null;
  now: string;
  arrivalOpensAt: string;
  arrivalClosesAt: string;
  arrivedAt: string | null;
  leftAt: string | null;
}

/** The header a visitor's page sends their link's token in, so it stays out of addresses and logs. */
export const VISIT_TOKEN_HEADER = 'X-Visit-Token';
