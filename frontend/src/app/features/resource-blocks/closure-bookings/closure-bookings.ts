import { formatDate } from '@angular/common';
import {
  Component,
  InjectionToken,
  LOCALE_ID,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, map, merge, of, switchMap, tap } from 'rxjs';
import {
  BookingMove,
  ClosurePlan,
  MoveOption,
  PlannedBooking,
} from '../../../core/models/resource-block.model';
import { ResourceBlockService } from '../../../core/services/resource-block.service';

/** What a closure does to the bookings in its time, as chosen (ADR-0070). */
export interface ClosureChoice {
  /** The bookings that move, and where. */
  moves: BookingMove[];
  /** How many are cancelled: under way, with nowhere to go, or chosen to be. */
  cancelled: number;
}

/** "Bookings moved: 2, cancelled: 1.", for the toast once it's closed; null when there were none. */
export function closureOutcome({ moves, cancelled }: ClosureChoice): string | null {
  const moved = moves.length;
  return moved + cancelled === 0
    ? null
    : $localize`:@@closureBookings.outcome:Bookings moved: ${moved}:moved:, cancelled: ${cancelled}:cancelled:.`;
}

/** "Cancelled" in the list of choices: no place. */
const CANCEL = '';

/**
 * How long the window has to stay put before it's planned, in ms: dates are typed a digit at a
 * time.
 */
export const CLOSURE_PLAN_DEBOUNCE = new InjectionToken<number>('CLOSURE_PLAN_DEBOUNCE', {
  factory: () => 250,
});

interface Row {
  booking: PlannedBooking;
  /** "Thu 10 Dec, 10:00-11:00". */
  when: string;
  /** "Ayşe Yılmaz · Sprint planning". */
  who: string;
  /** The chosen place's id, or CANCEL. */
  chosen: string;
  /** Names the choice for a screen reader: which booking it's for. */
  label: string;
}

/**
 * The bookings in the time a resource is to be closed, and what happens to each (ADR-0070):
 * it moves to a free place like it - the best one chosen, others to pick from - or, under way
 * or with nowhere to go, it's cancelled. Planned again whenever the resource or the time
 * changes; the parent sends `choice()` with the block, and calls `refresh()` when the save
 * found the plan out of date.
 */
@Component({
  selector: 'app-closure-bookings',
  styleUrl: './closure-bookings.scss',
  templateUrl: './closure-bookings.html',
})
export class ClosureBookings {
  readonly resourceId = input.required<string | null>();
  /** When the closure starts: a time, or 'now' for one that starts as it's saved. */
  readonly start = input.required<Date | 'now' | null>();
  readonly end = input.required<Date | null>();

  private readonly blocks = inject(ResourceBlockService);
  private readonly locale = inject(LOCALE_ID);

  /** True while the plan for the current time is on its way. */
  readonly loading = signal(false);
  protected readonly failed = signal(false);
  private readonly plan = signal<ClosurePlan | null>(null);
  /** Where each booking goes, by its id: a place, or CANCEL. */
  private readonly chosen = signal<ReadonlyMap<string, string>>(new Map());
  private readonly refreshes = new Subject<void>();

  protected readonly cancel = CANCEL;

  protected readonly rows = computed<Row[] | null>(() => {
    const plan = this.plan();
    if (!plan) {
      return null;
    }
    const chosen = this.chosen();
    return plan.bookings.map((booking) => {
      const when = this.when(booking);
      const owner = booking.userDisplayName ?? $localize`:@@common.someone:Someone`;
      return {
        booking,
        when,
        who: [owner, booking.note].filter((part) => !!part).join(' · '),
        chosen: chosen.get(booking.reservationId) ?? CANCEL,
        label: $localize`:@@closureBookings.whereTo:Where ${owner}:owner:'s booking of ${when}:when: goes`,
      };
    });
  });

  /** What to send with the block; null until the plan for the current time is known. */
  readonly choice = computed<ClosureChoice | null>(() => {
    const rows = this.rows();
    if (!rows || this.loading()) {
      return null;
    }
    const moving = rows.filter((row) => row.chosen !== CANCEL);
    return {
      moves: moving.map((row) => ({
        reservationId: row.booking.reservationId,
        resourceId: row.chosen,
      })),
      cancelled: rows.length - moving.length,
    };
  });

  /** "resource|start|end", or null while any of them is missing. */
  private readonly window = computed(() => {
    const resourceId = this.resourceId();
    const start = this.start();
    const end = this.end();
    if (!resourceId || !start || !end) {
      return null;
    }
    return `${resourceId}|${start === 'now' ? 'now' : start.getTime()}|${end.getTime()}`;
  });

  constructor() {
    merge(
      // Looking already while the time settles, so the old plan isn't sent for a new time.
      toObservable(this.window).pipe(
        tap(() => this.loading.set(true)),
        debounceTime(inject(CLOSURE_PLAN_DEBOUNCE)),
      ),
      this.refreshes.pipe(map(() => this.window())),
    )
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.failed.set(false);
        }),
        // Only the newest time counts.
        switchMap((window) => {
          const resourceId = this.resourceId();
          const start = this.start();
          const end = this.end();
          if (!window || !resourceId || !start || !end) {
            return of(null);
          }
          return this.blocks
            .plan({
              resourceId,
              startDateTime: (start === 'now' ? new Date() : start).toISOString(),
              endDateTime: end.toISOString(),
            })
            .pipe(catchError(() => of(undefined)));
        }),
        takeUntilDestroyed(),
      )
      .subscribe((plan) => {
        this.loading.set(false);
        this.failed.set(plan === undefined);
        this.keepChoices(plan ?? null);
        this.plan.set(plan ?? null);
      });
  }

  /** Plans again: someone booked or moved something since. */
  refresh(): void {
    this.refreshes.next();
  }

  protected choose(booking: PlannedBooking, event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.chosen.update((all) => new Map(all).set(booking.reservationId, value));
  }

  protected optionLabel(option: MoveOption): string {
    const parts = [option.name, option.location];
    if (option.capacity > 1) {
      parts.push($localize`:@@closureBookings.capacity:for ${option.capacity}:capacity:`);
    }
    if (option.missingFeatures.length) {
      parts.push(
        $localize`:@@closureBookings.missing:no ${option.missingFeatures.join(', ')}:features:`,
      );
    }
    return parts.join(' · ');
  }

  /**
   * Each booking goes where the plan says, unless someone chose otherwise before and that's
   * still on offer: a choice survives the plan being made again.
   */
  private keepChoices(plan: ClosurePlan | null): void {
    const before = this.chosen();
    this.chosen.set(
      new Map(
        (plan?.bookings ?? []).map((booking) => {
          const earlier = before.get(booking.reservationId);
          const stillOffered =
            earlier !== undefined &&
            (earlier === CANCEL || booking.options.some((o) => o.id === earlier));
          return [booking.reservationId, stillOffered ? earlier : (booking.moveTo ?? CANCEL)];
        }),
      ),
    );
  }

  private when(booking: PlannedBooking): string {
    const start = new Date(booking.startDateTime);
    const end = new Date(booking.endDateTime);
    const from = formatDate(start, 'EEE d MMM, HH:mm', this.locale);
    return start.toDateString() === end.toDateString()
      ? `${from}-${formatDate(end, 'HH:mm', this.locale)}`
      : $localize`:@@common.rangeTo:${from}:start: to ${formatDate(end, 'EEE d MMM, HH:mm', this.locale)}:end:`;
  }
}
