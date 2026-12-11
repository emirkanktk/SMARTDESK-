import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import {
  ClosedDay,
  ClosedDayBooking,
  CreateClosedDayRequest,
  PublicHoliday,
} from '../../../core/models/closed-day.model';
import { ClosedDaysService } from '../../../core/services/closed-days.service';
import { NotificationService } from '../../../core/services/notification.service';
import { fakeClosedDay } from '../../../../testing/booking-rules-fixtures';
import { CLOSED_DAY_PLAN_DEBOUNCE, ClosedDaysAdmin } from './closed-days';

describe('ClosedDaysAdmin', () => {
  // Monday 5 October 2026, mid-morning in Istanbul.
  const NOW = new Date('2026-10-05T07:30:00Z');
  const republic = fakeClosedDay();
  const eve = fakeClosedDay({
    id: 'closed-eve',
    date: '2026-10-28',
    name: 'Republic Day Eve',
    closesAt: '13:00:00',
  });

  const booking = (overrides: Partial<ClosedDayBooking> = {}): ClosedDayBooking => ({
    reservationId: 'rsv-1',
    resourceId: 'desk-1',
    resourceName: 'Desk 3',
    userId: 'user-1',
    userDisplayName: 'Ayşe Yılmaz',
    startDateTime: '2026-10-28T07:00:00Z',
    endDateTime: '2026-10-28T08:00:00Z',
    status: 'Confirmed',
    people: 1,
    endsAt: null,
    ...overrides,
  });
  const holiday = (overrides: Partial<PublicHoliday> = {}): PublicHoliday => ({
    date: '2027-01-01',
    name: "New Year's Day",
    closesAt: null,
    added: false,
    past: false,
    bookings: 0,
    ...overrides,
  });

  let plan: ReturnType<typeof vi.fn>;
  let create: ReturnType<typeof vi.fn>;
  let remove: ReturnType<typeof vi.fn>;
  let holidays: ReturnType<typeof vi.fn>;
  let addHolidays: ReturnType<typeof vi.fn>;
  let success: ReturnType<typeof vi.fn>;
  let confirmSpy: ReturnType<typeof vi.spyOn>;
  let fixture: ComponentFixture<ClosedDaysAdmin>;
  let element: HTMLElement;

  beforeEach(async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
    plan = vi.fn(() => of({ bookings: [] }));
    create = vi.fn((request: CreateClosedDayRequest) =>
      of({ id: 'closed-new', closesAt: null, ...request }),
    );
    remove = vi.fn(() => of(undefined));
    holidays = vi.fn(() => of([]));
    addHolidays = vi.fn(() => of([]));
    success = vi.fn();
    confirmSpy = vi.spyOn(window, 'confirm').mockReturnValue(true);

    await TestBed.configureTestingModule({
      imports: [ClosedDaysAdmin],
      providers: [
        {
          provide: ClosedDaysService,
          useValue: { plan, create, remove, holidays, addHolidays },
        },
        // Planned at once: no typing to wait for here.
        { provide: CLOSED_DAY_PLAN_DEBOUNCE, useValue: 0 },
        { provide: NotificationService, useValue: { success } },
      ],
    }).compileComponents();
  });

  afterEach(() => {
    vi.useRealTimers();
    confirmSpy.mockRestore();
  });

  async function render(days: ClosedDay[] = [republic, eve]): Promise<void> {
    fixture = TestBed.createComponent(ClosedDaysAdmin);
    fixture.componentRef.setInput('days', days);
    fixture.componentRef.setInput('timeZone', 'Europe/Istanbul');
    element = fixture.nativeElement;
    await settle();
  }

  /** The day is planned for after a pause: let it pass. */
  async function settle(): Promise<void> {
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
  }

  /** Visible text with a space between elements, which textContent leaves out. */
  function text(el: Element): string {
    const parts: string[] = [];
    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
      parts.push(walker.currentNode.textContent!);
    }
    return parts.join(' ').replace(/\s+/g, ' ').trim();
  }

  const all = (selector: string) => Array.from(element.querySelectorAll(selector)).map(text);
  const field = <T extends HTMLElement = HTMLInputElement>(selector: string) =>
    element.querySelector<T>(selector)!;
  const errorUnder = (selector: string) =>
    field(selector).closest('.field')!.querySelector('.field-error')?.textContent?.trim();
  const submitButton = () => field<HTMLButtonElement>('form.add button[type=submit]');

  async function set(selector: string, value: string): Promise<void> {
    const el = field(selector);
    el.value = value;
    el.dispatchEvent(new Event('input'));
    el.dispatchEvent(new Event('blur'));
    await settle();
  }

  async function click(selector: string): Promise<void> {
    field<HTMLElement>(selector).click();
    await settle();
  }

  async function submit(): Promise<void> {
    field<HTMLFormElement>('form.add').dispatchEvent(new Event('submit'));
    await settle();
  }

  it('lists the closed days to come, earliest first, all day or from a time', async () => {
    await render();

    expect(all('.day')).toEqual([
      'Wednesday, October 28, 2026 Republic Day Eve From 13:00 Open again',
      'Thursday, October 29, 2026 Republic Day All day Open again',
    ]);
    expect(field('.day button').getAttribute('aria-label')).toBe(
      'Open the office again on Wednesday, October 28, 2026',
    );
  });

  it('says when no day is closed', async () => {
    await render([]);

    expect(text(field('.none'))).toBe('No closed days to come.');
    expect(element.querySelector('.days')).toBeNull();
  });

  it('closes a day nobody has booked, and lists it', async () => {
    await render([]);
    await set('#closed-date', '2026-11-02');
    await set('#closed-name', '  Moving day ');

    expect(plan).toHaveBeenLastCalledWith('2026-11-02', null);
    expect(text(field('.plan'))).toBe('No bookings run into it.');
    expect(text(submitButton())).toBe('Close the day');

    await submit();

    expect(create).toHaveBeenCalledWith({
      date: '2026-11-02',
      name: 'Moving day',
      closesAt: null,
      cancelReservations: false,
    });
    expect(success).toHaveBeenCalledWith('The office is closed on Monday, November 2, 2026.');
    expect(all('.day .name')).toEqual(['Moving day']);
    expect(field('#closed-date').value).toBe('');
  });

  it('shows what closing it would do to the bookings it runs into, and lets them go with it', async () => {
    plan.mockReturnValue(
      of({
        bookings: [
          booking({ endsAt: '2026-10-28T10:00:00Z', people: 3 }),
          booking({
            reservationId: 'rsv-2',
            resourceName: 'Room A',
            userDisplayName: null,
            startDateTime: '2026-10-28T11:00:00Z',
            endDateTime: '2026-10-28T12:00:00Z',
          }),
        ],
      }),
    );
    await render([]);
    await set('#closed-date', '2026-10-28');
    await set('#closed-name', 'Republic Day Eve');
    await click('.check-option input');

    expect(field('#closed-at').value).toBe('13:00');
    expect(plan).toHaveBeenLastCalledWith('2026-10-28', '13:00');
    expect(text(field('.plan .summary'))).toContain('Bookings it runs into: 2.');
    expect(all('.booking .who')).toEqual(['Desk 3 · Ayşe Yılmaz and 2 more', 'Room A · Someone']);
    expect(all('.booking .fate')).toEqual([
      `Ends at ${local('2026-10-28T10:00:00Z')} instead`,
      'Cancelled',
    ]);
    expect(text(submitButton())).toBe('Close it, cancelling or cutting short the bookings (2)');

    await submit();

    expect(create).toHaveBeenCalledWith({
      date: '2026-10-28',
      name: 'Republic Day Eve',
      closesAt: '13:00',
      cancelReservations: true,
    });
    expect(success).toHaveBeenCalledWith(
      'The office is closed on Wednesday, October 28, 2026. Bookings cancelled or cut short: 2.',
    );
  });

  it("keeps to the days that may be closed, a reason, and an early close's time before asking", async () => {
    await render([]);
    await set('#closed-date', '2026-10-04');
    await submit();

    expect(create).not.toHaveBeenCalled();
    expect(errorUnder('#closed-date')).toBe('Choose today or a day to come.');
    expect(errorUnder('#closed-name')).toBe("Say why it's closed, such as Republic Day.");
    expect(plan).not.toHaveBeenCalled();

    await set('#closed-date', '2028-10-07');
    expect(errorUnder('#closed-date')).toBe('A day can be closed at most 732 days ahead.');

    await set('#closed-date', '2026-10-05');
    await set('#closed-name', '   ');
    await click('.check-option input');
    await set('#closed-at', '00:00');
    await submit();

    expect(create).not.toHaveBeenCalled();
    expect(errorUnder('#closed-name')).toBe("Say why it's closed, such as Republic Day.");
    expect(errorUnder('#closed-at')).toContain('A day closed from midnight is closed all day');
  });

  it('plans again when someone booked the day meanwhile', async () => {
    create.mockReturnValue(
      throwError(
        () => new ApiError(409, 'Conflict', '1 booking(s)…', {}, 'closed-day-has-bookings'),
      ),
    );
    await render([]);
    await set('#closed-date', '2026-11-02');
    await set('#closed-name', 'Moving day');
    plan.mockClear();
    plan.mockReturnValue(of({ bookings: [booking({ startDateTime: '2026-11-02T07:00:00Z' })] }));

    await submit();

    expect(text(field('form.add .alert-error'))).toBe(
      'Someone booked that day meanwhile. Look at the bookings it runs into, then close it again.',
    );
    expect(plan).toHaveBeenCalledTimes(1);
    expect(text(submitButton())).toBe('Close it, cancelling or cutting short the bookings (1)');
  });

  it('says on the day when the office is closed on it already', async () => {
    create.mockReturnValue(
      throwError(
        () =>
          new ApiError(
            409,
            'Conflict',
            'The office is already closed on Monday 2 November 2026.',
            {},
            'closed-day-exists',
          ),
      ),
    );
    await render([]);
    await set('#closed-date', '2026-11-02');
    await set('#closed-name', 'Moving day');
    await submit();

    expect(errorUnder('#closed-date')).toBe(
      'The office is already closed on Monday 2 November 2026.',
    );
  });

  it('opens a day again once confirmed', async () => {
    await render();
    confirmSpy.mockReturnValueOnce(false);
    await click('.day button');

    expect(remove).not.toHaveBeenCalled();

    await click('.day button');

    expect(confirmSpy).toHaveBeenLastCalledWith(
      'Open the office again on Wednesday, October 28, 2026? Bookings that closing it cancelled stay cancelled.',
    );
    expect(remove).toHaveBeenCalledWith('closed-eve');
    expect(all('.day .name')).toEqual(['Republic Day']);
    expect(success).toHaveBeenCalledWith(
      'The office is open again on Wednesday, October 28, 2026.',
    );
  });

  it("shows a year's public holidays, and closes the office on those to come", async () => {
    holidays.mockReturnValue(
      of([
        holiday({ date: '2026-01-01', past: true }),
        holiday({
          date: '2026-10-28',
          name: 'Republic Day Eve',
          closesAt: '13:00:00',
          bookings: 2,
        }),
        holiday({ date: '2026-10-29', name: 'Republic Day', added: true }),
      ]),
    );
    const added = {
      id: 'closed-new',
      date: '2026-10-28',
      name: 'Republic Day Eve',
      closesAt: '13:00:00',
    };
    addHolidays.mockReturnValue(of([added]));
    await render([republic]);

    await click('.holidays > button');

    expect(field('.holidays > button').getAttribute('aria-expanded')).toBe('true');
    expect(holidays).toHaveBeenCalledWith(2026);
    expect(all('.holiday')).toEqual([
      "Thursday, January 1, 2026 New Year's Day Past",
      'Wednesday, October 28, 2026 Republic Day Eve (from 13:00) Bookings that day: 2',
      'Thursday, October 29, 2026 Republic Day Closed already',
    ]);
    const add = field<HTMLButtonElement>('.holiday-panel .btn-primary');
    expect(text(add)).toBe(
      'Close the office on the holidays to come (1), cancelling or cutting short their bookings (2)',
    );

    holidays.mockClear();
    await click('.holiday-panel .btn-primary');

    expect(addHolidays).toHaveBeenCalledWith({ year: 2026, cancelReservations: true });
    expect(all('.day .name')).toEqual(['Republic Day Eve', 'Republic Day']);
    expect(success).toHaveBeenCalledWith(
      'The office is closed on the holidays to come. Days added: 1.',
    );
    expect(holidays).toHaveBeenCalledWith(2026);
  });

  it("says when a year's holidays aren't known, and loads the year chosen", async () => {
    holidays.mockReturnValue(
      throwError(
        () =>
          new ApiError(400, 'Validation failed', null, {
            Year: ["Turkey's public holidays are known for 2026, 2027."],
          }),
      ),
    );
    await render();
    await click('.holidays > button');

    expect(text(field('.holiday-panel .alert-error'))).toBe(
      "Turkey's public holidays are known for 2026, 2027.",
    );

    holidays.mockReturnValue(of([holiday()]));
    const year = field<HTMLSelectElement>('#holiday-year');
    expect(Array.from(year.options).map((o) => o.value)).toEqual(['2026', '2027']);
    year.value = '2027';
    year.dispatchEvent(new Event('change'));
    await settle();

    expect(holidays).toHaveBeenLastCalledWith(2027);
    expect(element.querySelector('.holiday-panel .alert-error')).toBeNull();
    expect(text(field('.holiday-panel .btn-primary'))).toBe(
      'Close the office on the holidays to come (1)',
    );
  });

  it('waits for the plan before the day can be closed', async () => {
    plan.mockReturnValue(new Subject<never>());
    await render([]);
    await set('#closed-date', '2026-11-02');

    expect(text(field('.plan'))).toBe('Looking for bookings that day…');
    expect(submitButton().disabled).toBe(true);
  });
});

/** "13:00" in the browser's zone, as the page shows a time. */
function local(iso: string): string {
  const date = new Date(iso);
  return `${String(date.getHours()).padStart(2, '0')}:${String(date.getMinutes()).padStart(2, '0')}`;
}
