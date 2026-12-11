import { formatDate } from '@angular/common';
import {
  Component,
  InjectionToken,
  LOCALE_ID,
  computed,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { Subject, catchError, debounceTime, finalize, map, merge, of, switchMap, tap } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import { RULE_STEP_MINUTES } from '../../../core/models/booking-rules.model';
import {
  CLOSED_DAY_EXISTS,
  CLOSED_DAY_HAS_BOOKINGS,
  CLOSED_DAY_LIMITS,
  ClosedDay,
  ClosedDayBooking,
  ClosedDayPlan,
  PublicHoliday,
} from '../../../core/models/closed-day.model';
import { ClosedDaysService } from '../../../core/services/closed-days.service';
import { NotificationService } from '../../../core/services/notification.service';
import { minutesOf } from '../../../shared/utils/booking-rules';
import {
  closedDate,
  closingTime,
  dateOfDay,
  dayNumber,
  officeDate,
} from '../../../shared/utils/closed-days';
import { applyServerErrors } from '../../../shared/utils/server-errors';

/** How long the day has to stay put before it's planned, in ms: dates are typed a digit at a time. */
export const CLOSED_DAY_PLAN_DEBOUNCE = new InjectionToken<number>('CLOSED_DAY_PLAN_DEBOUNCE', {
  factory: () => 250,
});

/** Where an eve's afternoon starts, the time a day that closes early is offered with. */
const EVE_CLOSES_AT = '13:00';
const DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/;

/** A booking closing the day would take, as the page lists it. */
interface PlanRow {
  booking: ClosedDayBooking;
  /** "Thu 29 Oct, 10:00-11:00". */
  when: string;
  /** "Desk 3 · Ayşe Yılmaz and 2 more". */
  who: string;
  /** "Cancelled" or "Ends at 13:00 instead". */
  fate: string;
}

/**
 * The days the office is closed (ADR-0071), on the booking rules page: the ones to come, with a
 * way to open each again; a form to close a day - all day, or from a time on - that shows first
 * what it would do to the bookings it runs into; and Turkey's public holidays, to close the
 * office on a year's at once.
 */
@Component({
  imports: [ReactiveFormsModule],
  selector: 'app-closed-days',
  styleUrl: './closed-days.scss',
  templateUrl: './closed-days.html',
})
export class ClosedDaysAdmin {
  /** The days closed from the office's today on, as the rules came. */
  readonly days = input.required<ClosedDay[]>();
  /** The office's time zone: its calendar is the one days are closed on. */
  readonly timeZone = input.required<string>();

  private readonly service = inject(ClosedDaysService);
  private readonly notifications = inject(NotificationService);
  private readonly locale = inject(LOCALE_ID);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly limits = CLOSED_DAY_LIMITS;
  protected readonly closingTime = closingTime;

  /** The closed days on the page, earliest first: as they came, then as they're closed and opened. */
  protected readonly list = linkedSignal(() => byDate(this.days()));
  /** The day being opened again. */
  protected readonly opening = signal<string | null>(null);

  /** The office's today, and the last day that may be closed: the date picker's bounds. */
  protected readonly today = computed(() => officeDate(this.timeZone()));
  protected readonly lastDay = computed(() =>
    dateOfDay(dayNumber(this.today()) + CLOSED_DAY_LIMITS.maxDaysAhead),
  );

  protected readonly form = this.fb.group({
    date: [
      '',
      [Validators.required, (control: AbstractControl<string>) => this.dateRange(control)],
    ],
    name: [
      '',
      [Validators.required, Validators.maxLength(CLOSED_DAY_LIMITS.nameMaxLength), notBlank],
    ],
    closesEarly: [false],
    closesAt: [
      { value: EVE_CLOSES_AT, disabled: true },
      [Validators.required, onQuarterHour, afterMidnight],
    ],
  });
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  // getRawValue: the closing time counts only while it's asked for, but is kept meanwhile.
  protected readonly value = toSignal(
    this.form.valueChanges.pipe(map(() => this.form.getRawValue())),
    { initialValue: this.form.getRawValue() },
  );

  /** True while the plan for the current day is on its way. */
  protected readonly planning = signal(false);
  protected readonly planFailed = signal(false);
  private readonly plan = signal<ClosedDayPlan | null>(null);
  private readonly replans = new Subject<void>();

  protected readonly planRows = computed(
    () => this.plan()?.bookings.map((booking) => this.planRow(booking)) ?? null,
  );

  protected readonly closeLabel = computed(() => {
    const count = this.planning() ? 0 : (this.plan()?.bookings.length ?? 0);
    return count > 0
      ? $localize`:@@closedDays.closeTaking:Close it, cancelling or cutting short the bookings (${count}:count:)`
      : $localize`:@@closedDays.close:Close the day`;
  });

  /** "date|closesAt" to plan for; null while the day isn't one that can be closed. */
  private readonly planKey = computed(() => {
    const { date, closesEarly, closesAt } = this.value();
    if (!this.closable(date)) return null;
    if (!closesEarly) return `${date}|`;
    const minutes = minutesOf(closesAt);
    return closesAt && minutes > 0 && minutes % RULE_STEP_MINUTES === 0
      ? `${date}|${closesAt}`
      : null;
  });

  protected readonly holidayYears = computed(() => {
    const year = Number(this.today().slice(0, 4));
    return [year, year + 1];
  });
  /** Late in the year, the next year's holidays are the ones to close the office on. */
  protected readonly holidayYear = linkedSignal(() => {
    const [year, next] = this.holidayYears();
    return Number(this.today().slice(5, 7)) >= 11 ? next : year;
  });
  protected readonly showHolidays = signal(false);
  protected readonly holidays = signal<PublicHoliday[] | null>(null);
  protected readonly holidaysLoading = signal(false);
  protected readonly holidaysError = signal<string | null>(null);
  protected readonly addingHolidays = signal(false);
  private readonly holidayLoads = new Subject<number>();

  /** The year's holidays still to come that the office isn't closed on yet. */
  protected readonly holidaysToAdd = computed(
    () => this.holidays()?.filter((holiday) => !holiday.added && !holiday.past) ?? [],
  );
  protected readonly addHolidaysLabel = computed(() => {
    const count = this.holidaysToAdd().length;
    const bookings = this.holidaysToAdd().reduce((sum, holiday) => sum + holiday.bookings, 0);
    return bookings > 0
      ? $localize`:@@closedDays.addHolidaysTaking:Close the office on the holidays to come (${count}:count:), cancelling or cutting short their bookings (${bookings}:bookings:)`
      : $localize`:@@closedDays.addHolidays:Close the office on the holidays to come (${count}:count:)`;
  });

  constructor() {
    const closesAt = this.form.controls.closesAt;
    this.form.controls.closesEarly.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe((early) => (early ? closesAt.enable() : closesAt.disable()));

    merge(
      // Looking already while the day settles, so the old plan isn't counted for a new day.
      toObservable(this.planKey).pipe(
        tap(() => this.planning.set(true)),
        debounceTime(inject(CLOSED_DAY_PLAN_DEBOUNCE)),
      ),
      this.replans.pipe(map(() => this.planKey())),
    )
      .pipe(
        tap(() => {
          this.planning.set(true);
          this.planFailed.set(false);
        }),
        // Only the newest day counts.
        switchMap((key) => {
          if (!key) return of(null);
          const [date, time] = key.split('|');
          return this.service.plan(date, time || null).pipe(catchError(() => of(undefined)));
        }),
        takeUntilDestroyed(),
      )
      .subscribe((plan) => {
        this.planning.set(false);
        this.planFailed.set(plan === undefined);
        this.plan.set(plan ?? null);
      });

    this.holidayLoads
      .pipe(
        tap(() => {
          this.holidaysLoading.set(true);
          this.holidaysError.set(null);
        }),
        // Only the newest year counts.
        switchMap((year) =>
          this.service.holidays(year).pipe(
            map((list) => ({ list, error: null })),
            catchError((error: unknown) =>
              of({
                list: null,
                error:
                  yearProblem(error) ??
                  $localize`:@@closedDays.holidaysFailed:The public holidays could not be loaded.`,
              }),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ list, error }) => {
        this.holidaysLoading.set(false);
        this.holidays.set(list);
        this.holidaysError.set(error);
      });
  }

  /** Plans the day again: the plan couldn't be had, or someone booked meanwhile. */
  protected replan(): void {
    this.replans.next();
  }

  /** "Thursday, October 29, 2026". */
  protected dateOf(day: ClosedDay | PublicHoliday): string {
    return formatDate(day.date, 'fullDate', this.locale);
  }

  /** Names the button for a screen reader: which day it opens. */
  protected openLabel(day: ClosedDay): string {
    const date = closedDate(day, this.locale);
    return $localize`:@@closedDays.openLabel:Open the office again on ${date}:date:`;
  }

  protected dateError(): string | null {
    const control = this.form.controls.date;
    if (!control.touched || !control.errors) return null;
    if (control.hasError('server')) return control.getError('server') as string;
    if (control.hasError('past')) {
      return $localize`:@@closedDays.inPast:Choose today or a day to come.`;
    }
    if (control.hasError('tooFar')) {
      const days = CLOSED_DAY_LIMITS.maxDaysAhead;
      return $localize`:@@closedDays.tooFar:A day can be closed at most ${days}:days: days ahead.`;
    }
    return $localize`:@@closedDays.chooseDate:Choose the day.`;
  }

  protected nameError(): string | null {
    const control = this.form.controls.name;
    if (!control.touched || !control.errors) return null;
    if (control.hasError('server')) return control.getError('server') as string;
    if (control.hasError('maxlength')) {
      const max = CLOSED_DAY_LIMITS.nameMaxLength;
      return $localize`:@@closedDays.nameTooLong:At most ${max}:max: characters.`;
    }
    return $localize`:@@closedDays.nameRequired:Say why it's closed, such as Republic Day.`;
  }

  protected closesAtError(): string | null {
    const control = this.form.controls.closesAt;
    if (!control.touched || !control.errors) return null;
    if (control.hasError('server')) return control.getError('server') as string;
    if (control.hasError('midnight')) {
      return $localize`:@@closedDays.closesAtMidnight:A day closed from midnight is closed all day: untick "closes early" instead.`;
    }
    return $localize`:@@closedDays.closesAtQuarter:Use a time on the quarter hour, such as 13:00 or 13:15.`;
  }

  protected close(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    if (this.planning()) return;

    const value = this.form.getRawValue();
    const taking = this.plan()?.bookings.length ?? 0;
    this.saving.set(true);
    this.formError.set(null);
    this.service
      .create({
        date: value.date,
        name: value.name.trim(),
        closesAt: value.closesEarly ? value.closesAt : null,
        cancelReservations: taking > 0,
      })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (day) => {
          this.list.update((days) => byDate([...days, day]));
          this.form.reset({ date: '', name: '', closesEarly: false, closesAt: EVE_CLOSES_AT });
          const date = closedDate(day, this.locale);
          this.notifications.success(
            taking > 0
              ? $localize`:@@closedDays.closedTaking:The office is closed on ${date}:date:. Bookings cancelled or cut short: ${taking}:count:.`
              : $localize`:@@closedDays.closedOn:The office is closed on ${date}:date:.`,
          );
          this.holidaysChanged();
        },
        error: (error: unknown) => this.closeFailed(error),
      });
  }

  protected open(day: ClosedDay): void {
    const date = closedDate(day, this.locale);
    if (
      !confirm(
        $localize`:@@closedDays.confirmOpen:Open the office again on ${date}:date:? Bookings that closing it cancelled stay cancelled.`,
      )
    ) {
      return;
    }

    this.opening.set(day.id);
    this.service
      .remove(day.id)
      .pipe(finalize(() => this.opening.set(null)))
      .subscribe({
        next: () => {
          this.list.update((days) => days.filter((existing) => existing.id !== day.id));
          this.notifications.success(
            $localize`:@@closedDays.opened:The office is open again on ${date}:date:.`,
          );
          this.holidaysChanged();
        },
        // Opened already, elsewhere: the toast has said it's not found.
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.list.update((days) => days.filter((existing) => existing.id !== day.id));
          }
        },
      });
  }

  protected toggleHolidays(): void {
    this.showHolidays.update((shown) => !shown);
    if (this.showHolidays() && !this.holidays()) {
      this.holidayLoads.next(this.holidayYear());
    }
  }

  protected chooseYear(event: Event): void {
    const year = Number((event.target as HTMLSelectElement).value);
    this.holidayYear.set(year);
    this.holidays.set(null);
    this.holidayLoads.next(year);
  }

  protected reloadHolidays(): void {
    this.holidayLoads.next(this.holidayYear());
  }

  protected addHolidays(): void {
    const year = this.holidayYear();
    const taking = this.holidaysToAdd().some((holiday) => holiday.bookings > 0);
    this.addingHolidays.set(true);
    this.holidaysError.set(null);
    this.service
      .addHolidays({ year, cancelReservations: taking })
      .pipe(finalize(() => this.addingHolidays.set(false)))
      .subscribe({
        next: (added) => {
          const ids = new Set(added.map((day) => day.id));
          this.list.update((days) => byDate([...days.filter((d) => !ids.has(d.id)), ...added]));
          const count = added.length;
          this.notifications.success(
            $localize`:@@closedDays.holidaysAdded:The office is closed on the holidays to come. Days added: ${count}:count:.`,
          );
          this.reloadHolidays();
        },
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 409) {
            this.reloadHolidays();
            this.holidaysError.set(
              $localize`:@@closedDays.holidaysChanged:Something changed meanwhile: look at the holidays again, then close the office on them.`,
            );
            return;
          }
          this.holidaysError.set(
            yearProblem(error) ??
              $localize`:@@closedDays.holidaysAddFailed:The office could not be closed on the holidays.`,
          );
        },
      });
  }

  /** "Republic Day Eve (from 13:00)". */
  protected holidayName(holiday: PublicHoliday): string {
    const name = holiday.name;
    if (!holiday.closesAt) return name;
    const time = holiday.closesAt.slice(0, 5);
    return $localize`:@@closedDays.holidayFrom:${name}:name: (from ${time}:time:)`;
  }

  /** "Closed already", "Past", or how many bookings closing it would take. */
  protected holidayState(holiday: PublicHoliday): string {
    if (holiday.added) return $localize`:@@closedDays.holidayAdded:Closed already`;
    if (holiday.past) return $localize`:@@closedDays.holidayPast:Past`;
    const count = holiday.bookings;
    return count > 0
      ? $localize`:@@closedDays.holidayBookings:Bookings that day: ${count}:count:`
      : $localize`:@@closedDays.holidayFree:No bookings`;
  }

  private closeFailed(error: unknown): void {
    if (error instanceof ApiError && error.status === 400) {
      const unmatched = applyServerErrors(this.form, error);
      this.formError.set(unmatched.length ? unmatched.join(' ') : null);
    } else if (error instanceof ApiError && error.code === CLOSED_DAY_EXISTS) {
      const control = this.form.controls.date;
      control.setErrors({ server: error.detail ?? error.title });
      control.markAsTouched();
    } else if (error instanceof ApiError && error.code === CLOSED_DAY_HAS_BOOKINGS) {
      this.formError.set(
        $localize`:@@closedDays.bookedMeanwhile:Someone booked that day meanwhile. Look at the bookings it runs into, then close it again.`,
      );
      this.replan();
    } else {
      this.formError.set($localize`:@@closedDays.closeFailed:The day could not be closed.`);
    }
  }

  /** A day was closed or opened: what the holidays say may have changed. */
  private holidaysChanged(): void {
    if (this.showHolidays()) this.reloadHolidays();
  }

  /** A day from the office's today to the last that may be closed. */
  private closable(date: string): boolean {
    return DATE_PATTERN.test(date) && date >= this.today() && date <= this.lastDay();
  }

  private dateRange(control: AbstractControl<string>): ValidationErrors | null {
    const date = control.value;
    if (!date || !DATE_PATTERN.test(date)) return null;
    if (date < this.today()) return { past: true };
    return date > this.lastDay() ? { tooFar: true } : null;
  }

  private planRow(booking: ClosedDayBooking): PlanRow {
    const owner = booking.userDisplayName ?? $localize`:@@common.someone:Someone`;
    const others = booking.people - 1;
    const people =
      others > 0
        ? $localize`:@@closedDays.andOthers:${owner}:owner: and ${others}:others: more`
        : owner;
    const endsAt = booking.endsAt ? formatDate(booking.endsAt, 'HH:mm', this.locale) : null;
    return {
      booking,
      when: this.when(new Date(booking.startDateTime), new Date(booking.endDateTime)),
      who: `${booking.resourceName} · ${people}`,
      fate: endsAt
        ? $localize`:@@closedDays.endsAt:Ends at ${endsAt}:time: instead`
        : $localize`:@@closedDays.cancelled:Cancelled`,
    };
  }

  private when(start: Date, end: Date): string {
    const from = formatDate(start, 'EEE d MMM, HH:mm', this.locale);
    return start.toDateString() === end.toDateString()
      ? `${from}-${formatDate(end, 'HH:mm', this.locale)}`
      : $localize`:@@common.rangeTo:${from}:start: to ${formatDate(end, 'EEE d MMM, HH:mm', this.locale)}:end:`;
  }
}

function byDate(days: readonly ClosedDay[]): ClosedDay[] {
  return [...days].sort((a, b) => a.date.localeCompare(b.date));
}

/** What a 400 says about the year - one the holidays aren't known for yet - or null. */
function yearProblem(error: unknown): string | null {
  return error instanceof ApiError && error.status === 400
    ? Object.values(error.fieldErrors).flat().join(' ') || error.detail || error.title
    : null;
}

function notBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value && !control.value.trim() ? { required: true } : null;
}

/** "13:15" yes, "13:10" no: the booking form's quarter hours. */
function onQuarterHour(control: AbstractControl<string>): ValidationErrors | null {
  return !control.value || minutesOf(control.value) % RULE_STEP_MINUTES === 0
    ? null
    : { quarterHour: true };
}

/** Closed from midnight is closed all day: that's the other choice. */
function afterMidnight(control: AbstractControl<string>): ValidationErrors | null {
  return control.value && minutesOf(control.value) === 0 ? { midnight: true } : null;
}
