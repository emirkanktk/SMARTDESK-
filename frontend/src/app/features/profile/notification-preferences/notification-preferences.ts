import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { finalize, map } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import { RULE_STEP_MINUTES } from '../../../core/models/booking-rules.model';
import {
  NOTIFICATION_KINDS,
  NotificationKind,
  NotificationPreferences,
} from '../../../core/models/notification-preferences.model';
import { NotificationPreferencesService } from '../../../core/services/notification-preferences.service';
import { NotificationService } from '../../../core/services/notification.service';
import { minutesOf } from '../../../shared/utils/booking-rules';
import { applyServerErrors } from '../../../shared/utils/server-errors';

/** The quiet hours a first tick offers: the night. */
const NIGHT = { from: '22:00', until: '07:00' };

function onQuarterHour(control: AbstractControl<string>): ValidationErrors | null {
  return control.value && minutesOf(control.value) % RULE_STEP_MINUTES !== 0
    ? { quarter: true }
    : null;
}

/** "HH:mm" of the API's "HH:mm:ss". */
function clock(time: string): string {
  return time.slice(0, 5);
}

interface KindRow {
  key: NotificationKind;
  label: string;
  hint: string;
}

/**
 * Which notifications reach the user's devices, and the hours none does (ADR-0072), on their
 * profile under the device's own switch: every kind, at any hour, until they say otherwise. What's
 * about their account always comes, and the inbox keeps every message either way.
 */
@Component({
  selector: 'app-notification-preferences',
  imports: [ReactiveFormsModule],
  styleUrl: './notification-preferences.scss',
  templateUrl: './notification-preferences.html',
})
export class NotificationPreferencesCard implements OnInit {
  private readonly service = inject(NotificationPreferencesService);
  private readonly notifications = inject(NotificationService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly saved = signal<NotificationPreferences | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.fb.group({
    morningSummary: true,
    reminders: true,
    meetings: true,
    bookings: true,
    visitors: true,
    announcements: true,
    quiet: false,
    quietFrom: this.fb.control({ value: NIGHT.from, disabled: true }, [
      Validators.required,
      onQuarterHour,
    ]),
    quietUntil: this.fb.control({ value: NIGHT.until, disabled: true }, [
      Validators.required,
      onQuarterHour,
    ]),
  });

  protected readonly value = toSignal(
    this.form.valueChanges.pipe(map(() => this.form.getRawValue())),
    { initialValue: this.form.getRawValue() },
  );

  protected readonly kinds = computed<KindRow[]>(() => {
    const at = clock(this.saved()?.summaryAt ?? '08:30');
    const rows: Record<NotificationKind, Omit<KindRow, 'key'>> = {
      morningSummary: {
        label: $localize`:@@notificationPrefs.morningSummary:Morning summary`,
        hint: $localize`:@@notificationPrefs.morningSummaryHint:Each working day at ${at}:time:: your bookings that day, how many of your team are in, and the visitors you expect.`,
      },
      reminders: {
        label: $localize`:@@notificationPrefs.reminders:Reminders`,
        hint: $localize`:@@notificationPrefs.remindersHint:Before a booking starts, before it's released for want of a check-in, and before it ends.`,
      },
      meetings: {
        label: $localize`:@@notificationPrefs.meetings:Meetings`,
        hint: $localize`:@@notificationPrefs.meetingsHint:Invitations, changes to meetings you're in, and people's answers.`,
      },
      bookings: {
        label: $localize`:@@notificationPrefs.bookings:Your bookings`,
        hint: $localize`:@@notificationPrefs.bookingsHint:Approvals, a place closed or moved, a day the office is closed, a time from the waiting list, a problem you reported fixed.`,
      },
      visitors: {
        label: $localize`:@@notificationPrefs.visitors:Visitors`,
        hint: $localize`:@@notificationPrefs.visitorsHint:A visitor you're hosting has arrived.`,
      },
      announcements: {
        label: $localize`:@@notificationPrefs.announcements:Announcements`,
        hint: $localize`:@@notificationPrefs.announcementsHint:News for the whole office.`,
      },
    };
    return NOTIFICATION_KINDS.map((key) => ({ key, ...rows[key] }));
  });

  protected readonly quietHint = computed(() => {
    const zone = this.saved()?.timeZone ?? '';
    return $localize`:@@notificationPrefs.quietHint:On the office's clock (${zone}:zone:). Nothing comes in them but notices about your account; what doesn't come stays in your inbox.`;
  });

  constructor() {
    const { quietFrom, quietUntil } = this.form.controls;
    this.form.controls.quiet.valueChanges.pipe(takeUntilDestroyed()).subscribe((quiet) => {
      if (quiet) {
        quietFrom.enable();
        quietUntil.enable();
      } else {
        quietFrom.disable();
        quietUntil.disable();
      }
    });
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);
    this.service.get().subscribe({
      next: (preferences) => this.show(preferences),
      error: () => this.loadFailed.set(true),
    });
  }

  protected timeError(name: 'quietFrom' | 'quietUntil'): string | null {
    const control = this.form.controls[name];
    if (!control.touched || !control.errors) return null;
    if (control.hasError('server')) return control.getError('server') as string;
    if (control.hasError('quarter')) {
      return $localize`:@@notificationPrefs.quarter:Use a time on the quarter hour, such as 22:00 or 22:15.`;
    }
    return $localize`:@@notificationPrefs.timeRequired:Choose a time.`;
  }

  /** Quiet hours that start when they end are no hours at all. */
  protected readonly sameTimes = computed(() => {
    const { quiet, quietFrom, quietUntil } = this.value();
    return quiet && !!quietFrom && quietFrom === quietUntil;
  });

  protected save(): void {
    if (this.form.invalid || this.sameTimes()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.saving.set(true);
    this.formError.set(null);
    this.service
      .save({
        morningSummary: value.morningSummary,
        reminders: value.reminders,
        meetings: value.meetings,
        bookings: value.bookings,
        visitors: value.visitors,
        announcements: value.announcements,
        quietFrom: value.quiet ? value.quietFrom : null,
        quietUntil: value.quiet ? value.quietUntil : null,
      })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (preferences) => {
          this.show(preferences);
          this.notifications.success(
            $localize`:@@notificationPrefs.saved:Your notification choices are saved.`,
          );
        },
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 400) {
            const unmatched = applyServerErrors(this.form, error);
            this.formError.set(unmatched.length ? unmatched.join(' ') : null);
          }
        },
      });
  }

  private show(preferences: NotificationPreferences): void {
    this.saved.set(preferences);
    const quiet = preferences.quietFrom !== null && preferences.quietUntil !== null;
    this.form.reset({
      morningSummary: preferences.morningSummary,
      reminders: preferences.reminders,
      meetings: preferences.meetings,
      bookings: preferences.bookings,
      visitors: preferences.visitors,
      announcements: preferences.announcements,
      quiet,
      quietFrom: quiet ? clock(preferences.quietFrom!) : NIGHT.from,
      quietUntil: quiet ? clock(preferences.quietUntil!) : NIGHT.until,
    });
  }
}
