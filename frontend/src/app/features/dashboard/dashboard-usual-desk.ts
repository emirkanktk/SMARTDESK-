import { formatDate } from '@angular/common';
import { Component, LOCALE_ID, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  Subject,
  catchError,
  debounceTime,
  finalize,
  interval,
  merge,
  of,
  startWith,
  switchMap,
} from 'rxjs';
import { DeskOption, UsualDesk, UsualDeskDay } from '../../core/models/dashboard.model';
import { DashboardService } from '../../core/services/dashboard.service';
import { NotificationService } from '../../core/services/notification.service';
import { ReminderAlertsService } from '../../core/services/reminder-alerts.service';
import { ReservationHubService } from '../../core/services/reservation-hub.service';
import { ReservationService } from '../../core/services/reservation.service';
import { Icon } from '../../shared/components/icon/icon';
import { addDays, startOfDay, toDateParam } from '../../shared/utils/date-time';

/** How often the card is asked for again: today's time starts at the next quarter hour. */
export const USUAL_DESK_REFRESH_MS = 60_000;

/** How soon after a booking changes the card is asked for again: changes come in bursts. */
export const USUAL_DESK_RELOAD_AFTER_MS = 400;

/** A day as the card shows it. */
export interface UsualDeskDayView {
  day: UsualDeskDay;
  /** "Today", "Tomorrow", "Mon 21 Dec". */
  label: string;
  /** "09:00–18:00". */
  time: string;
  /** How the day is, in a word or two: "Taken", "You have Desk 3-02"; null when it's free. */
  note: string | null;
  /** The desk a tap books: the usual one when it's free, the best other one when it isn't. */
  book: DeskOption | null;
  /** The button's words, and the same in full for a screen reader. */
  action: string;
  actionLabel: string;
}

/**
 * The user's usual desk (ADR-0075): the desk they book most, at the time they book it for, on
 * the next few days the office is open - each booked with one tap. A day they've a desk already
 * shows it; on one the desk is taken, blocked or out of use, the best free desk then is the one
 * to tap. Nothing shows for someone with no usual desk. Asked again every minute, and when a
 * booking changes anywhere; one that fails keeps what's shown.
 */
@Component({
  imports: [Icon],
  selector: 'app-dashboard-usual-desk',
  styleUrl: './dashboard-usual-desk.scss',
  templateUrl: './dashboard-usual-desk.html',
})
export class DashboardUsualDesk {
  private readonly service = inject(DashboardService);
  private readonly reservations = inject(ReservationService);
  private readonly hub = inject(ReservationHubService);
  private readonly notifications = inject(NotificationService);
  private readonly reminderAlerts = inject(ReminderAlertsService);
  private readonly locale = inject(LOCALE_ID);

  protected readonly desk = signal<UsualDesk | null>(null);
  /** The day being booked, by its date: no other tap counts meanwhile. */
  protected readonly booking = signal<string | null>(null);
  private readonly reloads = new Subject<void>();

  protected readonly days = computed((): UsualDeskDayView[] => {
    const desk = this.desk();
    if (!desk) return [];
    const today = toDateParam(startOfDay(new Date()));
    const tomorrow = toDateParam(addDays(startOfDay(new Date()), 1));
    return desk.days.map((day) => this.view(desk, day, today, tomorrow));
  });

  protected readonly why = computed(() => {
    const desk = this.desk();
    return desk
      ? $localize`:@@usualDesk.why:You've booked it ${desk.timesBooked}:count: times lately.`
      : '';
  });

  constructor() {
    const changed = merge(this.hub.created$, this.hub.updated$, this.hub.cancelled$).pipe(
      debounceTime(USUAL_DESK_RELOAD_AFTER_MS),
    );
    merge(
      interval(USUAL_DESK_REFRESH_MS).pipe(startWith(0)),
      changed,
      this.hub.reconnected$,
      this.reloads,
    )
      .pipe(
        switchMap(() =>
          this.service
            .getUsualDesk()
            .pipe(catchError(() => of(undefined as UsualDesk | undefined))),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((desk) => {
        if (desk !== undefined) {
          this.desk.set(desk);
        }
      });
  }

  /** Books the day's desk at the day's time, with the reminder the usual booking had. */
  protected book(view: UsualDeskDayView): void {
    const desk = this.desk();
    const target = view.book;
    if (!desk || !target || this.booking() !== null) return;

    if (desk.reminderMinutes !== null) {
      // Asked here because booking is a user action; asked at page load it would be blocked.
      this.reminderAlerts.requestPermissionIfUnasked();
    }
    this.booking.set(view.day.date);
    this.reservations
      .create({
        resourceId: target.resourceId,
        startDateTime: view.day.startDateTime,
        endDateTime: view.day.endDateTime,
        note: null,
        reminderMinutes: desk.reminderMinutes,
      })
      .pipe(finalize(() => this.booking.set(null)))
      .subscribe({
        next: (saved) => {
          const when = `${view.label} ${view.time}`;
          this.notifications.success(
            saved.status === 'Pending'
              ? $localize`:@@usualDesk.requested:Asked for: ${saved.resourceName}:desk:, ${when}:when:. An Admin approves it, and your inbox will say.`
              : $localize`:@@usualDesk.booked:Booked: ${saved.resourceName}:desk:, ${when}:when:.`,
          );
          this.reloads.next();
        },
        // The error toast says why; what's shown may be out of date.
        error: () => this.reloads.next(),
      });
  }

  private view(
    desk: UsualDesk,
    day: UsualDeskDay,
    today: string,
    tomorrow: string,
  ): UsualDeskDayView {
    const date = new Date(`${day.date}T00:00:00`);
    const label =
      day.date === today
        ? $localize`:@@usualDesk.today:Today`
        : day.date === tomorrow
          ? $localize`:@@usualDesk.tomorrow:Tomorrow`
          : formatDate(date, 'EEE d MMM', this.locale);
    const time = `${formatDate(day.startDateTime, 'HH:mm', this.locale)}–${formatDate(day.endDateTime, 'HH:mm', this.locale)}`;
    const book = day.state === 'Booked' ? null : day.state === 'Free' ? desk : day.instead;
    const target: DeskOption | null = book && {
      resourceId: book.resourceId,
      resourceName: book.resourceName,
      location: book.location,
    };
    const instead = day.state !== 'Free';
    return {
      day,
      label,
      time,
      note: this.note(desk, day),
      book: target,
      action: !target
        ? ''
        : instead
          ? $localize`:@@usualDesk.bookInstead:Book ${target.resourceName}:desk:`
          : desk.needsApproval
            ? $localize`:@@usualDesk.ask:Ask for it`
            : $localize`:@@usualDesk.book:Book`,
      actionLabel: !target
        ? ''
        : desk.needsApproval
          ? $localize`:@@usualDesk.askLabel:Ask for ${target.resourceName}:desk: (${target.location}:location:): ${label}:day: ${time}:time:`
          : $localize`:@@usualDesk.bookLabel:Book ${target.resourceName}:desk: (${target.location}:location:): ${label}:day: ${time}:time:`,
    };
  }

  private note(desk: UsualDesk, day: UsualDeskDay): string | null {
    switch (day.state) {
      case 'Booked':
        return day.booked && day.booked.resourceId !== desk.resourceId
          ? $localize`:@@usualDesk.bookedOther:You have ${day.booked.resourceName}:desk:`
          : $localize`:@@usualDesk.bookedThis:Booked`;
      case 'Taken':
        return day.instead
          ? $localize`:@@usualDesk.takenInstead:Taken. Free instead:`
          : $localize`:@@usualDesk.takenNone:Taken, and no other desk is free`;
      case 'Blocked':
        return day.instead
          ? $localize`:@@usualDesk.blockedInstead:Closed then. Free instead:`
          : $localize`:@@usualDesk.blockedNone:Closed then, and no other desk is free`;
      case 'OutOfUse':
        return day.instead
          ? $localize`:@@usualDesk.outOfUseInstead:Out of use. Free instead:`
          : $localize`:@@usualDesk.outOfUseNone:Out of use, and no other desk is free`;
      default:
        return null;
    }
  }
}
