import { DOCUMENT, formatDate } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, LOCALE_ID, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ApiError } from '../../core/models/api-error.model';
import { VisitInvitation as Invitation } from '../../core/models/visit.model';
import { VisitService, VisitStep } from '../../core/services/visit.service';
import { LanguageSwitch } from '../../shared/components/language-switch/language-switch';
import { Logo } from '../../shared/components/logo/logo';
import { ThemeSwitch } from '../../shared/components/theme-switch/theme-switch';

/** How often the page looks at the clock, to open "I'm here" when its time comes. */
const TICK_MS = 30_000;

/** What the visitor can do now. */
export type InvitationStage = 'early' | 'open' | 'late' | 'here' | 'gone';

export function invitationStage(invitation: Invitation, now: number): InvitationStage {
  if (invitation.leftAt) return 'gone';
  if (invitation.arrivedAt) return 'here';
  if (now < new Date(invitation.arrivalOpensAt).getTime()) return 'early';
  return now < new Date(invitation.arrivalClosesAt).getTime() ? 'open' : 'late';
}

/**
 * A visitor's invitation (`/visit/:visitId`, ADR-0069), opened on their own phone from the link
 * their host sent: no account and no shell. It says whose guest they are and when, with their
 * host's note, and has the one thing to do - "I'm here", around the time of the visit - which
 * tells their host; then, on the way out, "I'm leaving". The link's token is after '#', so it
 * never reaches a server's log; it stays in the address, so the page still works when it's
 * opened again.
 */
@Component({
  imports: [LanguageSwitch, Logo, RouterLink, ThemeSwitch],
  selector: 'app-visit-invitation',
  styleUrl: './visit-invitation.scss',
  templateUrl: './visit-invitation.html',
})
export class VisitInvitation implements OnInit {
  private readonly service = inject(VisitService);
  private readonly route = inject(ActivatedRoute);
  private readonly document = inject(DOCUMENT);
  private readonly locale = inject(LOCALE_ID);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly invitation = signal<Invitation | null>(null);
  protected readonly token = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly notFound = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly sending = signal(false);
  protected readonly stepError = signal<string | null>(null);
  /** The page's clock, set by the server's on every answer. */
  private readonly now = signal(Date.now());
  private offsetMs = 0;
  private visitId = '';

  protected readonly stage = computed(() => {
    const invitation = this.invitation();
    return invitation ? invitationStage(invitation, this.now()) : null;
  });

  ngOnInit(): void {
    this.visitId = this.route.snapshot.paramMap.get('visitId') ?? '';
    const token = this.document.location.hash.replace(/^#/, '');
    if (!/^[0-9a-f]{64}$/.test(token)) return;
    this.token.set(token);

    const tick = setInterval(() => this.now.set(Date.now() + this.offsetMs), TICK_MS);
    // Back on the page, it asks again: reception may have let them in meanwhile.
    const onVisible = () => {
      if (this.document.visibilityState === 'visible') this.load();
    };
    this.document.addEventListener('visibilitychange', onVisible);
    this.destroyRef.onDestroy(() => {
      clearInterval(tick);
      this.document.removeEventListener('visibilitychange', onVisible);
    });
    this.load();
  }

  protected load(): void {
    const token = this.token();
    if (!token) return;
    this.loading.set(this.invitation() === null);
    this.loadFailed.set(false);
    this.service
      .invitation(this.visitId, token)
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (invitation) => this.show(invitation),
        error: (error: unknown) => {
          if (statusOf(error) === 404) {
            this.invitation.set(null);
            this.notFound.set(true);
          } else if (this.invitation() === null) {
            this.loadFailed.set(true);
          }
        },
      });
  }

  protected say(step: VisitStep): void {
    const token = this.token();
    if (!token || this.sending()) return;
    this.sending.set(true);
    this.stepError.set(null);
    this.service
      .invitationStep(this.visitId, token, step)
      .pipe(finalize(() => this.sending.set(false)))
      .subscribe({
        next: (invitation) => this.show(invitation),
        error: (error: unknown) => {
          if (statusOf(error) === 404) {
            this.invitation.set(null);
            this.notFound.set(true);
            return;
          }
          this.stepError.set(
            error instanceof ApiError && error.detail
              ? error.detail
              : $localize`:@@visit.stepFailed:That didn't go through. Check your connection and try again.`,
          );
        },
      });
  }

  protected when(value: string): string {
    return formatDate(value, 'EEEE d MMMM, HH:mm', this.locale);
  }

  protected time(value: string): string {
    return formatDate(value, 'HH:mm', this.locale);
  }

  private show(invitation: Invitation): void {
    this.offsetMs = new Date(invitation.now).getTime() - Date.now();
    this.now.set(Date.now() + this.offsetMs);
    this.invitation.set(invitation);
    this.notFound.set(false);
  }
}

function statusOf(error: unknown): number | undefined {
  return error instanceof ApiError ? error.status : (error as HttpErrorResponse)?.status;
}
