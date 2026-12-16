// Shape of `GET /api/dashboard` - see docs/API_CONTRACTS.md, Dashboard.

import { Reservation } from './reservation.model';

export interface DashboardStats {
  activeResources: number;
  resourcesInUseNow: number;
  reservationsToday: number;
  /** The full count; `myUpcoming` itself is capped. */
  myUpcomingReservations: number;
}

export interface Dashboard {
  generatedAt: string;
  /** The IANA zone "today" was computed in. */
  timeZone: string;
  /** Local midnight and the next one, as UTC ISO strings (23 or 25 h apart on DST days). */
  todayStart: string;
  todayEnd: string;
  stats: DashboardStats;
  /** Every Confirmed reservation overlapping today, all resources, earliest first. */
  today: Reservation[];
  /** Confirmed reservations running right now, ending soonest first. */
  inUseNow: Reservation[];
  /** The caller's next Confirmed reservations that haven't started, at most 5. */
  myUpcoming: Reservation[];
}

// Shape of `GET /api/dashboard/usual-desk` (ADR-0075); 204, so null, when there's none.

/** Whether the usual desk is there to book on a day. */
export type UsualDeskDayState = 'Free' | 'Booked' | 'Taken' | 'Blocked' | 'OutOfUse';

export interface DeskOption {
  resourceId: string;
  resourceName: string;
  location: string;
}

/** A day the office is open, and the usual time on it. */
export interface UsualDeskDay {
  /** "2026-12-17", on the office's calendar. */
  date: string;
  /** Today's starts at the next quarter hour, once the usual start has gone by. */
  startDateTime: string;
  endDateTime: string;
  state: UsualDeskDayState;
  /** The desk the user has then already, this one or another: when Booked. */
  booked: DeskOption | null;
  /** The best free desk then, when the usual one isn't free; null when none is. */
  instead: DeskOption | null;
}

/** The desk the user books most, and the next days they could have it at their usual time. */
export interface UsualDesk {
  resourceId: string;
  resourceName: string;
  location: string;
  /** In the last eight weeks, those still to come included. */
  timesBooked: number;
  /** "09:00:00", on the office's clock. */
  usualStart: string;
  usualEnd: string;
  /** As the last booking at those times had it: a booking made from the card has it too. */
  reminderMinutes: number | null;
  /** A booking of a desk the user makes waits for an Admin's approval (ADR-0049). */
  needsApproval: boolean;
  days: UsualDeskDay[];
}
