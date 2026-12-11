import { formatDate } from '@angular/common';
import { ClosedDay } from '../../core/models/closed-day.model';
import { minutesOf, zonedTime } from './booking-rules';

const DAY_MINUTES = 24 * 60;
const DAY_MS = DAY_MINUTES * 60_000;

/** "2026-10-29" as days since 1 January 1970, the way `zonedTime` counts them. */
export function dayNumber(date: string): number {
  const [year, month, day] = date.split('-').map(Number);
  return Date.UTC(year, month - 1, day) / DAY_MS;
}

/** Days since 1 January 1970 as "2026-10-29". */
export function dateOfDay(day: number): string {
  return new Date(day * DAY_MS).toISOString().slice(0, 10);
}

/** "2026-12-10": the office's date at `now`, wherever the browser is. */
export function officeDate(timeZone: string, now: Date = new Date()): string {
  return dateOfDay(zonedTime(now, timeZone).day);
}

/** Minutes since 1 January 1970 on the office's clock at `instant`. */
function officeMinutes(instant: Date, timeZone: string): number {
  const at = zonedTime(instant, timeZone);
  return at.day * DAY_MINUTES + at.minutes;
}

/**
 * The first closed day that [start, end) runs into from `now` on (ADR-0071), as the API finds
 * it: the office is shut from the day's midnight, or the time it closes early, to the next
 * midnight. `closedDays` earliest first, as the API sends them.
 */
export function closureDuring(
  closedDays: readonly ClosedDay[],
  timeZone: string,
  start: Date,
  end: Date,
  now: Date,
): ClosedDay | null {
  const from = start > now ? start : now;
  if (end <= from) return null;
  const first = officeMinutes(from, timeZone);
  const last = officeMinutes(end, timeZone);
  return (
    closedDays.find((day) => {
      const midnight = dayNumber(day.date) * DAY_MINUTES;
      const shuts = midnight + (day.closesAt ? minutesOf(day.closesAt) : 0);
      return first < midnight + DAY_MINUTES && last > shuts;
    }) ?? null
  );
}

/** The closed day on `date` ("2026-10-29"), if any. */
export function closedDayOn(closedDays: readonly ClosedDay[], date: string): ClosedDay | null {
  return closedDays.find((day) => day.date === date) ?? null;
}

/** "13:00" for a day that closes early; null when it's closed all day. */
export function closingTime(day: ClosedDay): string | null {
  return day.closesAt ? day.closesAt.slice(0, 5) : null;
}

/** "Thursday, October 29, 2026". */
export function closedDate(day: ClosedDay, locale: string): string {
  return formatDate(day.date, 'fullDate', locale);
}

/** Why the office can't be booked then, as the API says it. */
export function closureRefusal(day: ClosedDay, locale: string): string {
  const date = closedDate(day, locale);
  const name = day.name;
  const time = closingTime(day);
  return time
    ? $localize`:@@closedDays.closesEarly:The office closes at ${time}:time: on ${date}:date:: ${name}:name:.`
    : $localize`:@@closedDays.closed:The office is closed on ${date}:date:: ${name}:name:.`;
}

/** "Closed: Republic Day" or "Closes at 13:00: Republic Day Eve", for a day on a calendar. */
export function closureLabel(day: ClosedDay): string {
  const name = day.name;
  const time = closingTime(day);
  return time
    ? $localize`:@@closedDays.closesAtLabel:Closes at ${time}:time:: ${name}:name:`
    : $localize`:@@closedDays.closedLabel:Closed: ${name}:name:`;
}
