import { NgTemplateOutlet, formatDate } from '@angular/common';
import { Component, DestroyRef, LOCALE_ID, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable, filter, finalize } from 'rxjs';
import { ApiError } from '../../core/models/api-error.model';
import {
  NewVisit,
  VISITOR_COMPANY_MAX,
  VISITOR_NAME_MAX,
  VISIT_NOTE_MAX,
  Visit,
} from '../../core/models/visit.model';
import { AuthService } from '../../core/services/auth.service';
import { browserTimeZone } from '../../core/services/dashboard.service';
import { InboxService } from '../../core/services/inbox.service';
import { NotificationService } from '../../core/services/notification.service';
import { VisitService, VisitStep } from '../../core/services/visit.service';
import { QrCode } from '../../shared/components/qr-code/qr-code';
import { fromDateTimeLocal, nextHalfHour, toDateTimeLocal } from '../../shared/utils/date-time';

/** How long after their time a visitor can still say they've arrived (VisitRules on the API). */
export const ARRIVAL_CLOSES_AFTER_MS = 12 * 60 * 60_000;

/** How often reception's list asks again while it's open. */
export const RECEPTION_REFRESH_MS = 30_000;

/** Where a visit is: still to come, in the office, gone again, or never came. */
export type VisitState = 'expected' | 'here' | 'left' | 'missed';

export function visitState(visit: Visit, now: number): VisitState {
  if (visit.leftAt) return 'left';
  if (visit.arrivedAt) return 'here';
  return new Date(visit.expectedAt).getTime() + ARRIVAL_CLOSES_AFTER_MS > now
    ? 'expected'
    : 'missed';
}

type Tab = 'mine' | 'reception';

/**
 * Visitors (`/visitors`, ADR-0069): someone registers a visitor and hands them the link shown
 * once - a QR code to scan, or a message to share - with which they say they've arrived; the
 * host is told, and the list here says who's in. Their host can say so too, give a new link or
 * call the visit off. Admins have reception besides: everyone's visitors today, to let them in
 * and see them out.
 */
@Component({
  imports: [NgTemplateOutlet, QrCode, ReactiveFormsModule],
  selector: 'app-visitors',
  styleUrl: './visitors.scss',
  templateUrl: './visitors.html',
})
export class Visitors implements OnInit {
  private readonly service = inject(VisitService);
  private readonly auth = inject(AuthService);
  private readonly inbox = inject(InboxService);
  private readonly notifications = inject(NotificationService);
  private readonly locale = inject(LOCALE_ID);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly maxName = VISITOR_NAME_MAX;
  protected readonly maxCompany = VISITOR_COMPANY_MAX;
  protected readonly maxNote = VISIT_NOTE_MAX;
  protected readonly isAdmin = this.auth.isAdmin;
  protected readonly tab = signal<Tab>('mine');

  protected readonly visits = signal<Visit[] | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly reception = signal<Visit[] | null>(null);
  protected readonly receptionFailed = signal(false);
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);
  /** The visit just registered, or given a new link, with its link: shown until it's closed. */
  protected readonly created = signal<NewVisit | null>(null);
  /** The visits with a change on its way. */
  protected readonly busy = signal<ReadonlySet<string>>(new Set());
  /** Ticks every minute, so a visit nobody came to moves on by itself. */
  private readonly now = signal(Date.now());
  private receptionTimer: ReturnType<typeof setInterval> | null = null;

  protected readonly canShare = typeof navigator !== 'undefined' && 'share' in navigator;

  protected readonly form = new FormGroup({
    visitorName: new FormControl('', {
      nonNullable: true,
      // Spaces alone aren't a name.
      validators: [
        Validators.required,
        Validators.pattern(/\S/),
        Validators.maxLength(VISITOR_NAME_MAX),
      ],
    }),
    visitorCompany: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(VISITOR_COMPANY_MAX)],
    }),
    expectedAt: new FormControl(toDateTimeLocal(nextHalfHour()), {
      nonNullable: true,
      validators: [Validators.required],
    }),
    note: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(VISIT_NOTE_MAX)],
    }),
    welcomeOnLobby: new FormControl(false, { nonNullable: true }),
  });

  /** Still to come or in the office now, soonest first. */
  protected readonly upcoming = computed(() => {
    const now = this.now();
    return (this.visits() ?? [])
      .filter((visit) => ['expected', 'here'].includes(visitState(visit, now)))
      .sort((a, b) => a.expectedAt.localeCompare(b.expectedAt));
  });

  /** The rest, latest first. */
  protected readonly past = computed(() => {
    const now = this.now();
    return (this.visits() ?? [])
      .filter((visit) => ['left', 'missed'].includes(visitState(visit, now)))
      .sort((a, b) => b.expectedAt.localeCompare(a.expectedAt));
  });

  ngOnInit(): void {
    this.load();
    const clock = setInterval(() => this.now.set(Date.now()), 60_000);
    this.destroyRef.onDestroy(() => {
      clearInterval(clock);
      this.stopReception();
    });
    // A visitor of the reader's arriving shows here at once.
    this.inbox.received$
      .pipe(
        filter((message) => message.kind === 'VisitorArrived'),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => this.load());
  }

  protected load(): void {
    this.loadFailed.set(false);
    this.service.mine().subscribe({
      next: (visits) => this.visits.set(visits),
      error: () => this.loadFailed.set(true),
    });
  }

  protected loadReception(): void {
    this.receptionFailed.set(false);
    this.service.onDay(null, browserTimeZone()).subscribe({
      next: (visits) => this.reception.set(visits),
      error: () => this.receptionFailed.set(true),
    });
  }

  protected selectTab(tab: Tab): void {
    this.tab.set(tab);
    if (tab === 'reception') {
      this.loadReception();
      this.stopReception();
      this.receptionTimer = setInterval(() => this.loadReception(), RECEPTION_REFRESH_MS);
    } else {
      this.stopReception();
      this.load();
    }
  }

  protected state(visit: Visit): VisitState {
    return visitState(visit, this.now());
  }

  protected when(value: string): string {
    return formatDate(value, 'EEE d MMM, HH:mm', this.locale);
  }

  protected time(value: string): string {
    return formatDate(value, 'HH:mm', this.locale);
  }

  protected nameError(): string | null {
    const control = this.form.controls.visitorName;
    if (!control.touched || control.valid) return null;
    return control.hasError('maxlength')
      ? $localize`:@@visitors.nameTooLong:Use at most ${VISITOR_NAME_MAX}:max: characters.`
      : $localize`:@@visitors.nameRequired:Write the visitor's name.`;
  }

  protected timeError(): string | null {
    const control = this.form.controls.expectedAt;
    if (!control.touched || fromDateTimeLocal(control.value)) return null;
    return $localize`:@@visitors.timeRequired:Choose when they're coming.`;
  }

  protected submit(): void {
    const expectedAt = fromDateTimeLocal(this.form.controls.expectedAt.value);
    if (this.form.invalid || !expectedAt) {
      this.form.markAllAsTouched();
      return;
    }
    const { visitorName, visitorCompany, note, welcomeOnLobby } = this.form.getRawValue();
    this.saving.set(true);
    this.formError.set(null);
    this.service
      .create({
        visitorName: visitorName.trim(),
        visitorCompany: visitorCompany.trim() || null,
        expectedAt: expectedAt.toISOString(),
        note: note.trim() || null,
        welcomeOnLobby,
      })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (created) => {
          this.created.set(created);
          this.visits.update((list) => [...(list ?? []), created.visit]);
          this.form.reset({ expectedAt: toDateTimeLocal(nextHalfHour()) });
        },
        error: (error: unknown) => {
          this.formError.set(
            error instanceof ApiError
              ? (Object.values(error.fieldErrors).flat()[0] ?? error.detail ?? error.message)
              : $localize`:@@visitors.createFailed:The visitor could not be registered. Please try again.`,
          );
        },
      });
  }

  /** The words that go with the link when it's shared: when, and what to do with it. */
  protected shareText(visit: Visit): string {
    return $localize`:@@visitors.shareText:You're expected at our office on ${this.when(visit.expectedAt)}:when:. When you arrive, open this link and tap "I'm here":`;
  }

  protected async share(created: NewVisit): Promise<void> {
    try {
      await navigator.share({
        title: $localize`:@@visitors.shareTitle:Your invitation`,
        text: this.shareText(created.visit),
        url: created.link,
      });
    } catch (error) {
      // Closing the share sheet isn't a failure; anything else falls back to copying.
      if ((error as DOMException)?.name !== 'AbortError') await this.copy(created.link);
    }
  }

  protected closeInvitation(): void {
    this.created.set(null);
  }

  protected async copy(link: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(link);
      this.notifications.success($localize`:@@checkInCode.copied:Link copied.`);
    } catch {
      this.notifications.error($localize`:@@checkInCode.copyFailed:The link could not be copied.`);
    }
  }

  protected newLink(visit: Visit): void {
    if (
      !confirm(
        $localize`:@@visitors.newLinkConfirm:Make a new link for ${visit.visitorName}:name:? The one they have stops working.`,
      )
    ) {
      return;
    }
    this.run(visit, this.service.newLink(visit.id), (renewed) => {
      this.created.set(renewed);
      this.replace(renewed.visit);
    });
  }

  protected record(visit: Visit, step: VisitStep): void {
    this.run(visit, this.service.record(visit.id, step), (changed) => this.replace(changed));
  }

  protected cancel(visit: Visit): void {
    if (
      !confirm(
        $localize`:@@visitors.cancelConfirm:Call off ${visit.visitorName}:name:'s visit? Their link stops working.`,
      )
    ) {
      return;
    }
    this.run(visit, this.service.cancel(visit.id), () => {
      this.visits.update((list) => (list ?? []).filter((v) => v.id !== visit.id));
      this.reception.update((list) => list && list.filter((v) => v.id !== visit.id));
      if (this.created()?.visit.id === visit.id) this.created.set(null);
      this.notifications.success(
        $localize`:@@visitors.cancelled:${visit.visitorName}:name:'s visit was called off.`,
      );
    });
  }

  protected isBusy(visit: Visit): boolean {
    return this.busy().has(visit.id);
  }

  private run<T>(visit: Visit, request: Observable<T>, done: (result: T) => void): void {
    this.busy.update((set) => new Set(set).add(visit.id));
    request
      .pipe(
        finalize(() =>
          this.busy.update((set) => {
            const next = new Set(set);
            next.delete(visit.id);
            return next;
          }),
        ),
      )
      .subscribe({ next: done, error: () => undefined });
  }

  /** The visit as it is now, in whichever list has it; reception keeps its host's name. */
  private replace(changed: Visit): void {
    this.visits.update((list) => list && list.map((v) => (v.id === changed.id ? changed : v)));
    this.reception.update(
      (list) =>
        list && list.map((v) => (v.id === changed.id ? { ...changed, hostName: v.hostName } : v)),
    );
  }

  private stopReception(): void {
    if (this.receptionTimer !== null) clearInterval(this.receptionTimer);
    this.receptionTimer = null;
  }
}
