import { formatDate } from '@angular/common';
import { Component, LOCALE_ID, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, interval, map, merge, of, switchMap } from 'rxjs';
import { OfficeDay, OfficeWeek } from '../../core/models/whos-in.model';
import { ReservationHubService } from '../../core/services/reservation-hub.service';
import { WhosInService } from '../../core/services/whos-in.service';
import { Icon } from '../../shared/components/icon/icon';
import { closingTime, closureLabel } from '../../shared/utils/closed-days';
import { addDays, parseDateParam, startOfDay, toDateParam } from '../../shared/utils/date-time';

/** How soon after a booking changes the week is asked for again: changes come in bursts. */
export const WEEK_RELOAD_AFTER_MS = 400;

/** A day as the chart draws it: a column of its people, the team's at its foot. */
export interface WeekColumn {
  /** "2026-12-03": Who's in opens at it. */
  date: string;
  /** "Thu", "3"; and in full, "Thursday 3 December". */
  weekday: string;
  dayOfMonth: string;
  when: string;
  today: boolean;
  past: boolean;
  people: number;
  /** The user's team, the user included, and everyone else. */
  team: number;
  rest: number;
  meIn: boolean;
  /** The column's height, as a share of the tallest day's: 0 to 100. */
  height: number;
  /** "Thursday 3 December: 14 people, 5 from your team, you're in." */
  label: string;
  /** The same in parts, for the tooltip: its number first. */
  peopleText: string;
  teamText: string | null;
  /** The office is closed that day (ADR-0071): "Closed: Republic Day"; null when it's open. */
  closedText: string | null;
  /** The same in a word or two, over the column: "Closed", "Closes 13:00". */
  closedShort: string | null;
}

/**
 * How full the office is each day of this week, or the next (ADR-0067): a column a day, as many
 * people as Who's in would list, the user's team at its foot in their teal and everyone else in
 * grey above, with a dot under the days the user is in. The office's workdays show, and any
 * other day someone's in. Each column opens Who's in at its day; a table says the same in rows.
 * Bookings made, moved or cancelled meanwhile show within a moment.
 */
@Component({
  imports: [RouterLink, Icon],
  selector: 'app-dashboard-week',
  styleUrl: './dashboard-week.scss',
  templateUrl: './dashboard-week.html',
})
export class DashboardWeek {
  private readonly service = inject(WhosInService);
  private readonly hub = inject(ReservationHubService);
  private readonly locale = inject(LOCALE_ID);

  /** 0 for this week, 1 for the next. */
  protected readonly offset = signal(0);
  protected readonly asTable = signal(false);
  protected readonly week = signal<OfficeWeek | null>(null);
  /** A week is being asked for: what's shown is the one before, dimmed. */
  protected readonly refreshing = signal(false);
  protected readonly loadFailed = signal(false);
  private readonly retries = new Subject<void>();
  private readonly today = signal(toDateParam(startOfDay(new Date())));

  protected readonly hasTeam = computed(() => this.week()?.hasTeam ?? false);

  /** The workdays, and any other day someone's in. */
  protected readonly columns = computed((): WeekColumn[] => {
    const week = this.week();
    if (!week) return [];
    const shown = week.days.filter((day) => day.workday || day.people > 0);
    const tallest = Math.max(1, ...shown.map((day) => day.people));
    return shown.map((day) => this.column(day, tallest));
  });

  protected readonly empty = computed(
    () => this.week() !== null && this.columns().every((column) => column.people === 0),
  );
  /** The user is in on a day shown: the dot needs its key. */
  protected readonly meIn = computed(() => this.columns().some((column) => column.meIn));

  constructor() {
    // After midnight, today is another day.
    interval(60_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.today.set(toDateParam(startOfDay(new Date()))));

    // The week shown, asked again when another is chosen, when a booking changes anywhere, and
    // after a lost connection: what's shown stays, dimmed, until the answer comes.
    const ask = computed(() =>
      toDateParam(addDays(parseDateParam(this.today())!, this.offset() * 7)),
    );
    const changed = merge(this.hub.created$, this.hub.updated$, this.hub.cancelled$).pipe(
      debounceTime(WEEK_RELOAD_AFTER_MS),
      map(() => ask()),
    );
    merge(
      toObservable(ask),
      changed,
      this.hub.reconnected$.pipe(map(() => ask())),
      this.retries.pipe(map(() => ask())),
    )
      .pipe(
        switchMap((date) => {
          this.refreshing.set(true);
          this.loadFailed.set(false);
          return this.service.week(date).pipe(
            catchError(() => {
              this.loadFailed.set(true);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((week) => {
        this.refreshing.set(false);
        if (week) {
          this.week.set(week);
        }
      });
  }

  protected show(offset: number): void {
    this.offset.set(offset);
  }

  protected retry(): void {
    this.retries.next();
  }

  private column(day: OfficeDay, tallest: number): WeekColumn {
    const date = parseDateParam(day.date)!;
    const team = Math.min(day.fromMyTeam, day.people);
    const fromTeam = this.hasTeam() && team > 0;
    // The sentence's parts, then the tooltip's lines, which stand alone.
    const parts = [
      peopleWords(day.people),
      fromTeam ? $localize`:@@week.fromTeam:${team}:count: from your team` : null,
      day.meIn ? $localize`:@@week.youreIn:you're in` : null,
    ];
    const peopleText =
      day.people === 0 ? $localize`:@@week.nobodyTip:Nobody` : peopleWords(day.people);
    const teamText = fromTeam ? $localize`:@@week.fromTeamTip:${team}:count: from your team` : null;
    const when = formatDate(date, 'EEEE d MMMM', this.locale);
    const closedText = day.closed ? closureLabel(day.closed) : null;
    const closesAt = day.closed ? closingTime(day.closed) : null;
    return {
      date: day.date,
      weekday: formatDate(date, 'EEE', this.locale),
      dayOfMonth: formatDate(date, 'd', this.locale),
      when,
      today: day.date === this.today(),
      past: day.date < this.today(),
      people: day.people,
      team,
      rest: day.people - team,
      meIn: day.meIn,
      height: Math.round((day.people / tallest) * 1000) / 10,
      label: `${when}${closedText ? ` (${closedText})` : ''}: ${parts.filter(Boolean).join(', ')}.`,
      peopleText,
      teamText,
      closedText,
      closedShort: !day.closed
        ? null
        : closesAt
          ? $localize`:@@week.closesAt:Closes ${closesAt}:time:`
          : $localize`:@@week.closed:Closed`,
    };
  }
}

/** "nobody", "1 person", "14 people". */
function peopleWords(count: number): string {
  if (count === 0) return $localize`:@@week.nobody:nobody`;
  if (count === 1) return $localize`:@@week.onePerson:1 person`;
  return $localize`:@@week.people:${count}:count: people`;
}
