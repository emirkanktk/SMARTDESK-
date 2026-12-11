import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { ClosedDay } from '../../core/models/closed-day.model';
import { OfficeDay, OfficeWeek } from '../../core/models/whos-in.model';
import { Reservation } from '../../core/models/reservation.model';
import { ReservationHubService } from '../../core/services/reservation-hub.service';
import { WhosInService } from '../../core/services/whos-in.service';
import { fakeReservation } from '../../../testing/reservation-fixtures';
import { DashboardWeek, WEEK_RELOAD_AFTER_MS } from './dashboard-week';

/** Visible text, its white space as it reads. */
const text = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();

function day(
  date: string,
  people: number,
  fromMyTeam = 0,
  meIn = false,
  workday = true,
): OfficeDay {
  return { date, workday, people, fromMyTeam, meIn, closed: null };
}

function closedDay(date: string, name: string, closesAt: string | null = null): ClosedDay {
  return { id: `closed-${date}`, date, name, closesAt };
}

/** The week of Thursday 3 December 2026: the user is in on Monday and today. */
function week(overrides: Partial<OfficeWeek> = {}): OfficeWeek {
  return {
    weekStart: '2026-11-30',
    timeZone: 'Europe/Istanbul',
    hasTeam: true,
    days: [
      day('2026-11-30', 10, 4, true),
      day('2026-12-01', 20, 5),
      day('2026-12-02', 0),
      day('2026-12-03', 14, 6, true),
      day('2026-12-04', 5),
      day('2026-12-05', 0, 0, false, false),
      day('2026-12-06', 2, 1, false, false),
    ],
    ...overrides,
  };
}

describe('DashboardWeek', () => {
  let get: ReturnType<typeof vi.fn>;
  let hub: {
    created$: Subject<Reservation>;
    updated$: Subject<Reservation>;
    cancelled$: Subject<Reservation>;
    reconnected$: Subject<void>;
  };
  let fixture: ComponentFixture<DashboardWeek>;
  let element: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(new Date('2026-12-03T10:00:00'));
    get = vi.fn(() => of(week()));
    hub = {
      created$: new Subject(),
      updated$: new Subject(),
      cancelled$: new Subject(),
      reconnected$: new Subject(),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: WhosInService, useValue: { week: get } },
        { provide: ReservationHubService, useValue: hub },
      ],
    });
  });

  afterEach(() => {
    fixture?.destroy();
    vi.useRealTimers();
  });

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(DashboardWeek);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  async function click(target: HTMLElement): Promise<void> {
    target.click();
    await fixture.whenStable();
  }

  function button(label: string): HTMLButtonElement {
    const found = [...element.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => text(b) === label,
    );
    if (!found) throw new Error(`No "${label}" button`);
    return found;
  }

  function days(): HTMLAnchorElement[] {
    return [...element.querySelectorAll<HTMLAnchorElement>('.chart a.day')];
  }

  /** "Mon 30": a column's day, in its two lines. */
  function axis(column: HTMLElement): string {
    return `${text(column.querySelector('.weekday')!)} ${text(column.querySelector('.date')!)}`;
  }

  /** A column's parts from its foot up, with how much of it each is. */
  function parts(column: HTMLElement): string[] {
    return [...column.querySelectorAll<HTMLElement>('.segment')].map(
      (segment) =>
        `${segment.classList.contains('team') ? 'team' : 'rest'} ${segment.style.flexGrow}`,
    );
  }

  it("draws a column for each workday and any other day someone's in, as tall as its people", async () => {
    await render();

    expect(get).toHaveBeenCalledWith('2026-12-03');
    const columns = days();
    // Saturday is no workday and nobody's in; Sunday isn't one either, but two people are.
    expect(columns.map(axis)).toEqual(['Mon 30', 'Tue 1', 'Wed 2', 'Thu 3', 'Fri 4', 'Sun 6']);
    expect(columns.map((column) => text(column.querySelector('.value')!))).toEqual([
      '10',
      '20',
      '0',
      '14',
      '5',
      '2',
    ]);
    // Heights against the tallest day, Tuesday's 20.
    expect(
      columns.map((column) =>
        column.querySelector<HTMLElement>('.bar')!.style.getPropertyValue('--h'),
      ),
    ).toEqual(['50', '100', '0', '70', '25', '10']);
    expect(parts(columns[0])).toEqual(['team 4', 'rest 6']);
    expect(parts(columns[2])).toEqual([]);
    expect(parts(columns[4])).toEqual(['rest 5']);
  });

  it("says each day in words, links it to Who's in, and marks today, the days gone and the user", async () => {
    await render();

    const [monday, , , thursday] = days();
    expect(thursday.getAttribute('aria-label')).toBe(
      "Thursday 3 December: 14 people, 6 from your team, you're in.",
    );
    expect(thursday.getAttribute('aria-current')).toBe('date');
    expect(thursday.classList).toContain('today');
    expect(monday.classList).toContain('past');
    expect(monday.getAttribute('aria-current')).toBeNull();
    expect(days()[2].getAttribute('aria-label')).toBe('Wednesday 2 December: nobody.');
    expect(days()[5].getAttribute('aria-label')).toBe(
      'Sunday 6 December: 2 people, 1 from your team.',
    );
    expect(new URL(thursday.href).pathname).toBe('/whos-in');
    expect(new URL(thursday.href).searchParams.get('date')).toBe('2026-12-03');
    expect(days().map((column) => column.querySelector('.me')!.classList.contains('in'))).toEqual([
      true,
      false,
      false,
      true,
      false,
      false,
    ]);
    expect([...thursday.querySelector('.tip')!.children].map(text)).toEqual([
      '14 people',
      '6 from your team',
      "You're in",
    ]);
    expect([...element.querySelectorAll('.legend li')].map(text)).toEqual([
      'Your team',
      'Others',
      "You're in",
    ]);
  });

  it('draws one part for someone in no team, and keys only the user', async () => {
    get.mockReturnValue(
      of(week({ hasTeam: false, days: [day('2026-11-30', 3, 0, true), day('2026-12-01', 1)] })),
    );
    await render();

    expect(parts(days()[0])).toEqual(['rest 3']);
    expect(days()[0].getAttribute('aria-label')).toBe("Monday 30 November: 3 people, you're in.");
    expect(days()[1].getAttribute('aria-label')).toBe('Tuesday 1 December: 1 person.');
    expect([...element.querySelectorAll('.legend li')].map(text)).toEqual(["You're in"]);
  });

  it('keys nothing when there is one part and the user is in on no day', async () => {
    get.mockReturnValue(of(week({ hasTeam: false, days: [day('2026-11-30', 3)] })));
    await render();

    expect(days()).toHaveLength(1);
    expect(element.querySelector('.legend')).toBeNull();
  });

  it('shows the next week, keeping this one dimmed until it comes', async () => {
    const next = new Subject<OfficeWeek>();
    await render();
    get.mockReturnValue(next);

    await click(button('Next week'));

    expect(get).toHaveBeenLastCalledWith('2026-12-10');
    expect(button('Next week').getAttribute('aria-pressed')).toBe('true');
    expect(element.querySelector('.chart')!.classList).toContain('refreshing');
    expect(days()).toHaveLength(6);

    next.next(week({ weekStart: '2026-12-07', days: [day('2026-12-07', 7)] }));
    await fixture.whenStable();
    expect(element.querySelector('.chart')!.classList).not.toContain('refreshing');
    expect(days().map(axis)).toEqual(['Mon 7']);
  });

  it('says which days the office is closed, or closes early, in words (ADR-0071)', async () => {
    get.mockReturnValue(
      of(
        week({
          days: [
            { ...day('2026-12-03', 3, 1), closed: closedDay('2026-12-03', 'Eve', '13:00:00') },
            { ...day('2026-12-04', 0), closed: closedDay('2026-12-04', 'Founders Day') },
          ],
        }),
      ),
    );
    await render();

    const [eve, closed] = days();
    expect(eve.getAttribute('aria-label')).toBe(
      'Thursday 3 December (Closes at 13:00: Eve): 3 people, 1 from your team.',
    );
    expect(text(eve.querySelector('.plot .closed')!)).toBe('Closes 13:00');
    expect(text(closed.querySelector('.plot .closed')!)).toBe('Closed');
    expect(text(closed.querySelector('.tip')!.children[0])).toBe('Closed: Founders Day');

    await click(button('Table'));

    const friday = element.querySelectorAll('tbody th')[1];
    expect(text(friday.querySelector('a')!)).toBe('Friday 4 December');
    expect(text(friday.querySelector('.closed-row')!)).toBe('Closed: Founders Day');
  });

  it('says the same in a table', async () => {
    await render();

    await click(button('Table'));

    expect(element.querySelector('.chart')).toBeNull();
    expect(element.querySelector('.legend')).toBeNull();
    const rows = [...element.querySelectorAll('tbody tr')].map((row) =>
      [...row.children].map(text),
    );
    expect(rows[0]).toEqual(['Monday 30 November', '10', '4', 'In']);
    expect(rows[3]).toEqual(['Thursday 3 December', '14', '6', 'In']);
    expect(rows[4]).toEqual(['Friday 4 December', '5', '0', '']);
    expect(element.querySelector('tbody tr.today th')!.textContent).toContain(
      'Thursday 3 December',
    );
    expect(button('Table').getAttribute('aria-pressed')).toBe('true');
  });

  it('says when nobody is in all week', async () => {
    get.mockReturnValue(of(week({ days: [day('2026-11-30', 0), day('2026-12-01', 0)] })));
    await render();

    expect(days()).toEqual([]);
    expect(text(element.querySelector('.empty-note')!)).toBe(
      'Nobody has booked anything this week yet.',
    );
  });

  it('asks again soon after bookings change, once for a burst, and after a lost connection', async () => {
    await render();
    expect(get).toHaveBeenCalledTimes(1);

    hub.created$.next(fakeReservation());
    hub.cancelled$.next(fakeReservation());
    // RxJS waits on setInterval, which the clock here fakes.
    vi.advanceTimersByTime(WEEK_RELOAD_AFTER_MS);
    await fixture.whenStable();
    expect(get).toHaveBeenCalledTimes(2);

    hub.reconnected$.next();
    await fixture.whenStable();
    expect(get).toHaveBeenCalledTimes(3);
  });

  it('says when the week could not be loaded, and tries again', async () => {
    get.mockReturnValue(throwError(() => new Error('offline')));
    await render();

    expect(text(element.querySelector('[role=alert]')!)).toContain('The week could not be loaded.');
    get.mockReturnValue(of(week()));
    await click(button('Try again'));

    expect(days()).toHaveLength(6);
  });
});
