import { formatDate } from '@angular/common';
import {
  Component,
  LOCALE_ID,
  OnInit,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize, map } from 'rxjs';
import { issueCategoryLabel } from '../../../core/i18n/labels';
import { ApiError } from '../../../core/models/api-error.model';
import { IssueReport } from '../../../core/models/issue.model';
import { RESOURCE_BLOCK_LIMITS, ResourceBlock } from '../../../core/models/resource-block.model';
import { ResourceBlockService } from '../../../core/services/resource-block.service';
import {
  addDays,
  fromDateTimeLocal,
  startOfDay,
  toDateTimeLocal,
} from '../../../shared/utils/date-time';
import {
  ClosureBookings,
  ClosureChoice,
} from '../../resource-blocks/closure-bookings/closure-bookings';

/** How long a resource stays out of use while its problem is fixed. */
export type CloseFor = 'today' | 'tomorrow' | 'week' | 'until';

/** The longest it's closed from here: further ahead is the blocked windows screen's job. */
export const CLOSE_MAX_DAYS = 30;

/** When a closure starting at `now` ends, or null for a date that isn't chosen yet. */
export function closesAt(choice: CloseFor, now: Date, until: Date | null): Date | null {
  switch (choice) {
    case 'today':
      return addDays(startOfDay(now), 1);
    case 'tomorrow':
      return addDays(startOfDay(now), 2);
    case 'week':
      return addDays(startOfDay(now), 8);
    case 'until':
      return until;
  }
}

/** What a closure did to the bookings in its time, for the page to say. */
export interface Closed {
  block: ResourceBlock;
  choice: ClosureChoice;
}

/**
 * Takes a resource out of use from a problem report (ADR-0037, ADR-0038): a blocked window
 * from now until a chosen time, with the problem as its reason. It shows first the bookings in
 * that time and where each moves - a free place like it, or cancelled when there's none
 * (ADR-0070) - and the people on them are told where and why. The calendar shows the window,
 * and nobody can book into it.
 */
@Component({
  imports: [ReactiveFormsModule, ClosureBookings],
  selector: 'app-take-out-of-use',
  styleUrl: './take-out-of-use.scss',
  templateUrl: './take-out-of-use.html',
})
export class TakeOutOfUse implements OnInit {
  readonly issue = input.required<IssueReport>();

  readonly closed = output<Closed>();
  readonly cancelled = output<void>();

  private readonly blocks = inject(ResourceBlockService);
  private readonly locale = inject(LOCALE_ID);

  protected readonly limits = RESOURCE_BLOCK_LIMITS;
  protected readonly maxDays = CLOSE_MAX_DAYS;
  protected readonly form = inject(NonNullableFormBuilder).group({
    for: ['today' as CloseFor],
    until: [toDateTimeLocal(addDays(new Date(), 1))],
    reason: [
      '',
      [
        Validators.required,
        Validators.pattern(/\S/),
        Validators.maxLength(RESOURCE_BLOCK_LIMITS.reasonMaxLength),
      ],
    ],
  });

  protected readonly value = toSignal(
    this.form.valueChanges.pipe(map(() => this.form.getRawValue())),
    {
      initialValue: this.form.getRawValue(),
    },
  );

  /** The end the choice gives, from now; null while a chosen date is missing or not valid. */
  protected readonly end = computed(() => endOf(this.value()), {
    // By value: a new Date for the same time isn't a new closure to plan.
    equal: (a, b) => a?.getTime() === b?.getTime(),
  });
  protected readonly endText = computed(() => {
    const end = this.end();
    return end ? formatDate(end, 'EEE d MMM, HH:mm', this.locale) : null;
  });

  /** The bookings in that time and where each goes. */
  private readonly bookings = viewChild(ClosureBookings);
  /** Still working out where the bookings go: nothing to save yet. */
  protected readonly planning = computed(() => this.bookings()?.loading() ?? false);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly triedToSave = signal(false);

  ngOnInit(): void {
    // The problem says why: "Air conditioning: too hot to sit in".
    const issue = this.issue();
    const reason = `${issueCategoryLabel(issue.category)}: ${issue.description}`;
    this.form.controls.reason.setValue(reason.slice(0, RESOURCE_BLOCK_LIMITS.reasonMaxLength));
  }

  protected close(): void {
    this.triedToSave.set(true);
    const end = this.end();
    if (this.form.invalid || !end || this.saving() || this.planning()) {
      return;
    }

    // What was shown: those moving go where chosen, the rest are cancelled. A booking made
    // since is a 409 to look at, when nothing was to be cancelled. Without a plan (it couldn't
    // be looked up), nothing moves and any booking in the way is a 409.
    const choice = this.bookings()?.choice() ?? { moves: [], cancelled: 0 };
    this.saving.set(true);
    this.error.set(null);
    this.blocks
      .create({
        resourceId: this.issue().resourceId,
        startDateTime: new Date().toISOString(),
        endDateTime: end.toISOString(),
        reason: this.form.controls.reason.value.trim(),
        moves: choice.moves,
        cancelReservations: choice.cancelled > 0,
      })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (block) => this.closed.emit({ block, choice }),
        error: (error: unknown) => {
          this.error.set(
            error instanceof ApiError && error.status !== 0 && error.status < 500
              ? (error.detail ?? error.title)
              : $localize`:@@takeOutOfUse.failed:It could not be closed. Check your connection and try again.`,
          );
          // Someone booked or moved something meanwhile: plan again, so the next try is right.
          if (
            error instanceof ApiError &&
            (error.code === 'block-overlaps-reservations' ||
              error.code === 'block-move-unavailable')
          ) {
            this.bookings()?.refresh();
          }
        },
      });
  }
}

/** The end a choice gives from now, if it's after now and at most CLOSE_MAX_DAYS ahead. */
function endOf(value: { for: CloseFor; until: string }): Date | null {
  const now = new Date();
  const end = closesAt(value.for, now, fromDateTimeLocal(value.until));
  return end && end > now && end <= addDays(now, CLOSE_MAX_DAYS) ? end : null;
}
