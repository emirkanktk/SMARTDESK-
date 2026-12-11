import { ClosedDay } from './closed-day.model';

/**
 * The others in the user's team (ADR-0066), as `GET /api/whos-in/teammates` answers: whose
 * bookings the floor plan colours as the team's. Empty outside a team.
 */
export interface Teammates {
  userIds: string[];
}

/**
 * How full the office is each day of a week (ADR-0067), as `GET /api/whos-in/week` answers:
 * the dashboard's chart. People are counted as Who's in counts them.
 */
export interface OfficeWeek {
  /** The week's Monday, "2026-11-30". */
  weekStart: string;
  timeZone: string;
  /** The user is in a team: each day's people are split into theirs and the rest. */
  hasTeam: boolean;
  /** Monday to Sunday. */
  days: OfficeDay[];
}

export interface OfficeDay {
  /** "2026-12-03". */
  date: string;
  /** One of the office's workdays (ADR-0046). */
  workday: boolean;
  people: number;
  /** How many of them are in the user's team, the user included. */
  fromMyTeam: number;
  /** The user is in that day. */
  meIn: boolean;
  /** The office is closed that day, or closes early (ADR-0071); null when it's open. */
  closed: ClosedDay | null;
}

/** Who's in the office on a day (ADR-0063), as `GET /api/whos-in` answers. */
export interface WhosIn {
  /** The day, "2026-11-26". */
  date: string;
  timeZone: string;
  /** The user is in a team, a Manager's own or an Employee's: they can see just theirs. */
  hasTeam: boolean;
  /** In the order of the request's language. */
  people: OfficePerson[];
  /** The office is closed that day, or closes early (ADR-0071); null when it's open. */
  closed: ClosedDay | null;
}

/** Someone who's in that day, with what they booked or said they'd come to, earliest first. */
export interface OfficePerson {
  userId: string;
  name: string;
  isMe: boolean;
  /** In the user's team, the user included. */
  inMyTeam: boolean;
  visits: OfficeVisit[];
}

/**
 * One place and time: their own booking, or a meeting someone else booked that they said they'd
 * come to (`invited`), with whose it is - null when that account is gone.
 */
export interface OfficeVisit {
  reservationId: string;
  resourceId: string;
  resourceName: string;
  resourceTypeName: string;
  location: string;
  startDateTime: string;
  endDateTime: string;
  checkedIn: boolean;
  invited: boolean;
  organizerName: string | null;
}
