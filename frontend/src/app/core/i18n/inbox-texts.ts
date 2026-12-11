import { formatDate } from '@angular/common';
import { describeSeries } from '../../shared/utils/recurrence';
import { InboxMessage } from '../models/inbox.model';
import { issueCategoryLabel } from './labels';

// The sentences of the inbox (ADR-0032). The API sends what happened and to which meeting;
// the words are written here, in the reader's language.

/** What happened, e.g. "Zeynep Kaya invited you to a meeting". */
export function inboxHeadline(message: InboxMessage): string {
  const sender = message.senderName ?? $localize`:@@common.someone:Someone`;
  switch (message.kind) {
    case 'MeetingInvitation':
      return $localize`:@@inbox.invited:${sender}:sender: invited you to a meeting`;
    case 'MeetingChanged':
      return $localize`:@@inbox.changed:${sender}:sender: changed a meeting you're invited to`;
    case 'MeetingCancelled':
      // Only a release has nobody behind it.
      return message.senderId === null
        ? $localize`:@@inbox.released:A meeting you were invited to was released because nobody checked in`
        : $localize`:@@inbox.cancelled:${sender}:sender: cancelled a meeting you were invited to`;
    case 'MeetingUninvited':
      return $localize`:@@inbox.uninvited:${sender}:sender: removed you from a meeting`;
    case 'MeetingAccepted':
      return $localize`:@@inbox.accepted:${sender}:sender: is coming to your meeting`;
    case 'MeetingDeclined':
      return $localize`:@@inbox.declined:${sender}:sender: can't come to your meeting`;
    case 'MeetingExtended':
      return $localize`:@@inbox.extended:${sender}:sender: extended a meeting you're invited to`;
    // One message for every date of a meeting that repeats (ADR-0035).
    case 'SeriesInvitation':
      return $localize`:@@inbox.seriesInvited:${sender}:sender: invited you to a meeting that repeats`;
    case 'SeriesCancelled':
      return $localize`:@@inbox.seriesCancelled:${sender}:sender: cancelled the rest of a meeting that repeats`;
    case 'SeriesAccepted':
      return $localize`:@@inbox.seriesAccepted:${sender}:sender: is coming to your meeting that repeats`;
    case 'SeriesDeclined':
      return $localize`:@@inbox.seriesDeclined:${sender}:sender: can't come to your meeting that repeats`;
    // A problem the reader reported at a resource (ADR-0037).
    case 'IssueResolved':
      return $localize`:@@inbox.issueResolved:The problem you reported is resolved`;
    // Its resource was closed for that time, e.g. while a problem is fixed (ADR-0038).
    case 'CancelledByBlock':
      return $localize`:@@inbox.cancelledByBlock:${sender}:sender: closed a resource, so a booking you're on was cancelled`;
    // Or it moved to a free place like it instead (ADR-0070).
    case 'MovedByBlock':
      return $localize`:@@inbox.movedByBlock:${sender}:sender: closed a resource, so a booking you're on moved`;
    // The office was closed for a day (ADR-0071).
    case 'CancelledByClosedDay':
      return $localize`:@@inbox.cancelledByClosedDay:${sender}:sender: closed the office, so a booking you're on was cancelled`;
    case 'ShortenedByClosedDay':
      return $localize`:@@inbox.shortenedByClosedDay:${sender}:sender: closed the office early, so a booking you're on ends sooner`;
    // What the reader was waiting for freed up, and it's theirs now (ADR-0043).
    case 'WaitlistBooked':
      return $localize`:@@inbox.waitlistBooked:A time you were waiting for freed up, and it's booked for you`;
    // A booking that waits for an Admin's approval (ADR-0049): to the Admins, then its outcome
    // to whoever asked.
    case 'ApprovalRequested':
      return $localize`:@@inbox.approvalRequested:${sender}:sender: asks for a booking that needs your approval`;
    case 'BookingApproved':
      return $localize`:@@inbox.bookingApproved:${sender}:sender: approved your booking`;
    case 'BookingDeclined':
      return $localize`:@@inbox.bookingDeclined:${sender}:sender: declined your booking`;
    case 'ApprovalLapsed':
      return $localize`:@@inbox.approvalLapsed:Nobody approved your booking before it started, so it lapsed`;
    // Said by the visitor with their own link, or by an Admin at reception (ADR-0069).
    case 'VisitorArrived':
      return message.senderId === null
        ? $localize`:@@inbox.visitorArrived:Your visitor is here`
        : $localize`:@@inbox.visitorLetIn:${sender}:sender: let your visitor in`;
  }
}

/**
 * What the message is about: a meeting's room, a visitor with their company (ADR-0069), or
 * where a booking moved from and to (ADR-0070).
 */
export function messageSubject(message: InboxMessage): string {
  if (message.kind === 'VisitorArrived' && message.note) {
    return `${message.resourceName} (${message.note})`;
  }
  return message.kind === 'MovedByBlock' && message.formerResourceName
    ? `${message.formerResourceName} → ${message.resourceName}`
    : message.resourceName;
}

/** "Mon 5 Oct, 10:00-11:00", or with both dates when the meeting runs past midnight. */
export function meetingWhen(
  meeting: Pick<InboxMessage, 'startDateTime' | 'endDateTime'>,
  locale: string,
): string {
  const start = new Date(meeting.startDateTime);
  const end = new Date(meeting.endDateTime);
  const from = formatDate(start, 'EEE d MMM, HH:mm', locale);
  return start.toDateString() === end.toDateString()
    ? `${from}-${formatDate(end, 'HH:mm', locale)}`
    : $localize`:@@common.rangeTo:${from}:start: to ${formatDate(end, 'EEE d MMM, HH:mm', locale)}:end:`;
}

/**
 * When the message's meeting is: "Mon 5 Oct, 10:00-11:00", or for one that repeats "from Mon
 * 12 Oct, every Monday until 2 Nov 2026, 10:00-11:00".
 */
export function messageWhen(message: InboxMessage, locale: string): string {
  if (message.kind === 'VisitorArrived') {
    // When they arrived.
    return formatDate(message.startDateTime, 'EEE d MMM, HH:mm', locale);
  }
  if (message.kind === 'IssueResolved') {
    // Its times are when the problem was reported and when it was resolved.
    const what = message.issueCategory ? issueCategoryLabel(message.issueCategory) : '';
    const reported = formatDate(message.startDateTime, 'EEE d MMM, HH:mm', locale);
    return what
      ? $localize`:@@inbox.issueWhen:${what}:category:, reported ${reported}:date:`
      : $localize`:@@inbox.issueReportedAt:reported ${reported}:date:`;
  }
  if (!message.series) {
    return meetingWhen(message, locale);
  }
  const from = formatDate(message.startDateTime, 'EEE d MMM', locale);
  const rule = describeSeries(message.series, locale);
  const time = `${formatDate(message.startDateTime, 'HH:mm', locale)}-${formatDate(message.endDateTime, 'HH:mm', locale)}`;
  return $localize`:@@inbox.seriesWhen:from ${from}:from:, ${rule}:rule:, ${time}:time:`;
}

/** The whole message on one line, for a toast or a desktop notification. */
export function inboxSummary(message: InboxMessage, locale: string): string {
  return $localize`:@@inbox.summary:${inboxHeadline(message)}:what:: ${messageSubject(message)}:resource:, ${messageWhen(message, locale)}:when:.`;
}
