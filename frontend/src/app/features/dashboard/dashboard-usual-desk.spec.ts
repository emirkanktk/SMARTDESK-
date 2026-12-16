import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { UsualDesk, UsualDeskDay } from '../../core/models/dashboard.model';
import { Reservation } from '../../core/models/reservation.model';
import { DashboardService } from '../../core/services/dashboard.service';
import { NotificationService } from '../../core/services/notification.service';
import { ReminderAlertsService } from '../../core/services/reminder-alerts.service';
import { ReservationHubService } from '../../core/services/reservation-hub.service';
import { ReservationService } from '../../core/services/reservation.service';
import { fakeReservation } from '../../../testing/reservation-fixtures';
import {
  DashboardUsualDesk,
  USUAL_DESK_REFRESH_MS,
  USUAL_DESK_RELOAD_AFTER_MS,
} from './dashboard-usual-desk';

/** Visible text, its white space as it reads. */
const text = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();

/** A local time on a day, as the API sends it: in UTC. */
const at = (date: string, time: string) => new Date(`${date}T${time}:00`).toISOString();

const DESK_3_02 = { resourceId: 'desk-3-02', resourceName: 'Desk 3-02', location: '3rd Floor' };

function day(date: string, overrides: Partial<UsualDeskDay> = {}, from = '09:00'): UsualDeskDay {
  return {
    date,
    startDateTime: at(date, from),
    endDateTime: at(date, '18:00'),
    state: 'Free',
    booked: null,
    instead: null,
    ...overrides,
  };
}

/** Desk 3-01 on the Wednesday 16 December 2026 it is, and the days after. */
function usualDesk(overrides: Partial<UsualDesk> = {}): UsualDesk {
  return {
    resourceId: 'desk-3-01',
    resourceName: 'Desk 3-01',
    location: '3rd Floor',
    timesBooked: 6,
    usualStart: '09:00:00',
    usualEnd: '18:00:00',
    reminderMinutes: 15,
    needsApproval: false,
    days: [
      day('2026-12-16', {}, '10:15'),
      day('2026-12-17', {
        state: 'Booked',
        booked: { ...DESK_3_02, resourceId: 'desk-3-01', resourceName: 'Desk 3-01' },
      }),
      day('2026-12-18', { state: 'Taken', instead: DESK_3_02 }),
      day('2026-12-21', { state: 'Booked', booked: DESK_3_02 }),
      day('2026-12-22', { state: 'OutOfUse' }),
    ],
    ...overrides,
  };
}

describe('DashboardUsualDesk', () => {
  let getUsualDesk: ReturnType<typeof vi.fn>;
  let create: ReturnType<typeof vi.fn>;
  let success: ReturnType<typeof vi.fn>;
  let requestPermission: ReturnType<typeof vi.fn>;
  let hub: {
    created$: Subject<Reservation>;
    updated$: Subject<Reservation>;
    cancelled$: Subject<Reservation>;
    reconnected$: Subject<void>;
  };
  let fixture: ComponentFixture<DashboardUsualDesk>;
  let element: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(new Date('2026-12-16T10:07:00'));
    getUsualDesk = vi.fn(() => of(usualDesk()));
    create = vi.fn(() => of(fakeReservation({ resourceName: 'Desk 3-01' })));
    success = vi.fn();
    requestPermission = vi.fn();
    hub = {
      created$: new Subject(),
      updated$: new Subject(),
      cancelled$: new Subject(),
      reconnected$: new Subject(),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: DashboardService, useValue: { getUsualDesk } },
        { provide: ReservationService, useValue: { create } },
        { provide: NotificationService, useValue: { success } },
        {
          provide: ReminderAlertsService,
          useValue: { requestPermissionIfUnasked: requestPermission },
        },
        { provide: ReservationHubService, useValue: hub },
      ],
    });
  });

  afterEach(() => {
    fixture?.destroy();
    vi.useRealTimers();
  });

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(DashboardUsualDesk);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  function days(): HTMLElement[] {
    return [...element.querySelectorAll<HTMLElement>('.day')];
  }

  function buttonIn(dayElement: HTMLElement): HTMLButtonElement | null {
    return dayElement.querySelector('button');
  }

  it('shows nothing for someone with no usual desk', async () => {
    getUsualDesk.mockReturnValue(of(null));
    await render();

    expect(element.querySelector('section')).toBeNull();
  });

  it('shows the desk and how each day is, with one button to book', async () => {
    await render();

    expect(text(element.querySelector('h2')!)).toBe('Your usual desk');
    expect(text(element.querySelector('.desk strong')!)).toBe('Desk 3-01');
    expect(text(element.querySelector('.desk span')!)).toBe('3rd Floor');
    // The day over its time, in two lines.
    expect(days().map((d) => [...d.querySelectorAll('.when > *')].map(text).join(' '))).toEqual([
      'Today 10:15–18:00',
      'Tomorrow 09:00–18:00',
      'Fri 18 Dec 09:00–18:00',
      'Mon 21 Dec 09:00–18:00',
      'Tue 22 Dec 09:00–18:00',
    ]);
    expect(days().map((d) => d.querySelector('.note') && text(d.querySelector('.note')!))).toEqual([
      null,
      'Booked',
      'Taken. Free instead:',
      'You have Desk 3-02',
      'Out of use, and no other desk is free',
    ]);
    expect(days().map((d) => buttonIn(d) && text(buttonIn(d)!))).toEqual([
      'Book',
      null,
      'Book Desk 3-02',
      null,
      null,
    ]);
    const [today] = days();
    expect(buttonIn(today)!.classList).toContain('btn-primary');
    expect(buttonIn(today)!.getAttribute('aria-label')).toBe(
      'Book Desk 3-01 (3rd Floor): Today 10:15–18:00',
    );
    expect(buttonIn(days()[2])!.classList).toContain('btn-secondary');
    expect(text(element.querySelector('.why')!)).toBe("You've booked it 6 times lately.");
  });

  it('books the day in one tap, with the usual reminder, and asks again', async () => {
    await render();

    buttonIn(days()[0])!.click();
    await fixture.whenStable();

    expect(requestPermission).toHaveBeenCalled();
    expect(create).toHaveBeenCalledWith({
      resourceId: 'desk-3-01',
      startDateTime: at('2026-12-16', '10:15'),
      endDateTime: at('2026-12-16', '18:00'),
      note: null,
      reminderMinutes: 15,
    });
    expect(success).toHaveBeenCalledWith('Booked: Desk 3-01, Today 10:15–18:00.');
    expect(getUsualDesk).toHaveBeenCalledTimes(2);
  });

  it('books the free desk instead on a day the usual one is taken', async () => {
    getUsualDesk.mockReturnValue(of(usualDesk({ reminderMinutes: null })));
    create.mockReturnValue(of(fakeReservation({ resourceName: 'Desk 3-02' })));
    await render();

    buttonIn(days()[2])!.click();
    await fixture.whenStable();

    expect(requestPermission).not.toHaveBeenCalled();
    expect(create).toHaveBeenCalledWith(
      expect.objectContaining({ resourceId: 'desk-3-02', reminderMinutes: null }),
    );
    expect(success).toHaveBeenCalledWith('Booked: Desk 3-02, Fri 18 Dec 09:00–18:00.');
  });

  it("asks for a desk that waits for an Admin's approval", async () => {
    getUsualDesk.mockReturnValue(of(usualDesk({ needsApproval: true })));
    create.mockReturnValue(of(fakeReservation({ resourceName: 'Desk 3-01', status: 'Pending' })));
    await render();

    const button = buttonIn(days()[0])!;
    expect(text(button)).toBe('Ask for it');
    expect(button.getAttribute('aria-label')).toBe(
      'Ask for Desk 3-01 (3rd Floor): Today 10:15–18:00',
    );
    button.click();
    await fixture.whenStable();

    expect(success).toHaveBeenCalledWith(
      'Asked for: Desk 3-01, Today 10:15–18:00. An Admin approves it, and your inbox will say.',
    );
  });

  it('takes no other tap while a booking is on its way, and asks again when it fails', async () => {
    const answer = new Subject<Reservation>();
    create.mockReturnValue(answer);
    await render();

    buttonIn(days()[0])!.click();
    await fixture.whenStable();
    expect(text(buttonIn(days()[0])!)).toBe('Booking…');
    expect(days().every((d) => !buttonIn(d) || buttonIn(d)!.disabled)).toBe(true);

    answer.error(new Error('taken'));
    await fixture.whenStable();
    expect(success).not.toHaveBeenCalled();
    expect(getUsualDesk).toHaveBeenCalledTimes(2);
    expect(buttonIn(days()[0])!.disabled).toBe(false);
  });

  it('asks again every minute, soon after bookings change, and after a lost connection', async () => {
    await render();
    expect(getUsualDesk).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(USUAL_DESK_REFRESH_MS);
    await fixture.whenStable();
    expect(getUsualDesk).toHaveBeenCalledTimes(2);

    hub.created$.next(fakeReservation());
    hub.updated$.next(fakeReservation());
    vi.advanceTimersByTime(USUAL_DESK_RELOAD_AFTER_MS);
    await fixture.whenStable();
    expect(getUsualDesk).toHaveBeenCalledTimes(3);

    hub.reconnected$.next();
    await fixture.whenStable();
    expect(getUsualDesk).toHaveBeenCalledTimes(4);
  });

  it("keeps what's shown when asking again fails, and shows nothing once there's no usual desk", async () => {
    await render();

    getUsualDesk.mockReturnValue(throwError(() => new Error('offline')));
    hub.reconnected$.next();
    await fixture.whenStable();
    expect(days().length).toBe(5);

    getUsualDesk.mockReturnValue(of(null));
    hub.reconnected$.next();
    await fixture.whenStable();
    expect(element.querySelector('section')).toBeNull();
  });
});
