/**
 * What someone wants on their phones and browsers (ADR-0072): each kind of notification on or off,
 * and quiet hours. Times are on the office's clock, in `timeZone`, "HH:mm:ss" as the API sends them.
 */
export interface NotificationPreferences {
  morningSummary: boolean;
  reminders: boolean;
  meetings: boolean;
  bookings: boolean;
  visitors: boolean;
  announcements: boolean;
  /** Both or neither; across midnight when `quietUntil` comes first. */
  quietFrom: string | null;
  quietUntil: string | null;
  /** When the morning summary goes on working days. */
  summaryAt: string;
  timeZone: string;
}

export type SaveNotificationPreferencesRequest = Omit<
  NotificationPreferences,
  'summaryAt' | 'timeZone'
>;

/** The kinds someone can turn off, in the order the profile lists them. */
export const NOTIFICATION_KINDS = [
  'morningSummary',
  'reminders',
  'meetings',
  'bookings',
  'visitors',
  'announcements',
] as const;

export type NotificationKind = (typeof NOTIFICATION_KINDS)[number];
