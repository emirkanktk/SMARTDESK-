// Shapes of the closed day endpoints - see docs/API_CONTRACTS.md, Closed days (ADR-0071).
import { ReservationStatus } from './reservation.model';

/**
 * A day the office is closed: nothing of any kind can be booked for it. On a day it closes
 * early, the morning is still open and only the time from `closesAt` on is closed.
 */
export interface ClosedDay {
  id: string;
  /** "2026-10-29", on the office's calendar. */
  date: string;
  /** Why: "Republic Day". */
  name: string;
  /** "13:00:00" on a day it closes early; null when it's closed all day. */
  closesAt: string | null;
}

export interface CreateClosedDayRequest {
  date: string;
  name: string;
  closesAt?: string | null;
  /**
   * The bookings it runs into go with it - cancelled, or cut short when they start before it
   * closes - and their people are told why. Without it, they're a 409 to look at first.
   */
  cancelReservations?: boolean;
}

/** What closing a day would do to the bookings it runs into, earliest first. */
export interface ClosedDayPlan {
  bookings: ClosedDayBooking[];
}

export interface ClosedDayBooking {
  reservationId: string;
  resourceId: string;
  resourceName: string;
  userId: string;
  /** "Ayşe Yılmaz"; null when the account is gone. */
  userDisplayName: string | null;
  startDateTime: string;
  endDateTime: string;
  status: Extract<ReservationStatus, 'Confirmed' | 'Pending'>;
  /** Its owner and everyone invited. */
  people: number;
  /** When it would end instead, cut short; null when it would be cancelled. */
  endsAt: string | null;
}

/** One of a year's public holidays in Turkey, and what closing the office for it would do. */
export interface PublicHoliday {
  date: string;
  /** In the app's language: "Republic Day". */
  name: string;
  /** "13:00:00" on an eve, closed from 1 pm; null when closed all day. */
  closesAt: string | null;
  /** The office is closed that day already. */
  added: boolean;
  /** It's gone: it can't be closed any more. */
  past: boolean;
  /** How many bookings closing it would cancel or cut short. */
  bookings: number;
}

export interface AddPublicHolidaysRequest {
  year: number;
  cancelReservations?: boolean;
}

/** A 409's code: bookings run into the time the day would be closed. */
export const CLOSED_DAY_HAS_BOOKINGS = 'closed-day-has-bookings';
/** A 409's code: the office is closed that day already. */
export const CLOSED_DAY_EXISTS = 'closed-day-exists';

// Validation limits enforced by the API; the form mirrors them for fast feedback.
export const CLOSED_DAY_LIMITS = {
  nameMaxLength: 150,
  /** How many days after the office's today a day may be closed. */
  maxDaysAhead: 2 * 366,
} as const;
