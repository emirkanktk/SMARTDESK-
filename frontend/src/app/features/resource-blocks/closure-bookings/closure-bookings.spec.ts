import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of } from 'rxjs';
import { ClosurePlan } from '../../../core/models/resource-block.model';
import { ResourceBlockService } from '../../../core/services/resource-block.service';
import { fakeMoveOption, fakePlannedBooking } from '../../../../testing/closure-plan-fixtures';
import { CLOSURE_PLAN_DEBOUNCE, ClosureBookings, closureOutcome } from './closure-bookings';

interface Inputs {
  resourceId?: string | null;
  start?: Date | 'now' | null;
  end?: Date | null;
}

describe('ClosureBookings', () => {
  const NOW = new Date('2026-10-07T12:00');
  const tonight = new Date('2026-10-08T00:00');
  const tomorrow = new Date('2026-10-09T00:00');

  const roomB = fakeMoveOption();
  const huddle = fakeMoveOption({ id: 'res-7', name: 'Huddle Room', capacity: 4 });
  const desk = fakeMoveOption({
    id: 'res-5',
    name: 'Desk 7',
    capacity: 1,
    missingFeatures: ['Projector', 'Whiteboard'],
  });

  let plan: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<ClosureBookings>;
  let element: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
    plan = vi.fn(() => of({ bookings: [] }));
  });

  afterEach(() => vi.useRealTimers());

  async function render(inputs: Inputs, debounce = 0): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: ResourceBlockService, useValue: { plan } },
        { provide: CLOSURE_PLAN_DEBOUNCE, useValue: debounce },
      ],
    });
    fixture = TestBed.createComponent(ClosureBookings);
    element = fixture.nativeElement;
    set({ resourceId: null, start: null, end: null, ...inputs });
    await settle();
  }

  function set(inputs: Inputs): void {
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
  }

  /** The plan is asked for after a pause: let it pass. */
  async function settle(ms = 0): Promise<void> {
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, ms));
    await fixture.whenStable();
  }

  const text = (el: Element) => el.textContent!.replace(/\s+/g, ' ').trim();
  const choice = () => fixture.componentInstance.choice();
  const places = () => [...element.querySelectorAll<HTMLSelectElement>('select.place')];

  async function choose(place: HTMLSelectElement, value: string): Promise<void> {
    place.value = value;
    place.dispatchEvent(new Event('change'));
    await fixture.whenStable();
  }

  it('plans nothing until it knows the resource and the time, then from now', async () => {
    await render({ start: 'now', end: tonight });

    expect(plan).not.toHaveBeenCalled();
    expect(text(element)).toBe('');
    expect(choice()).toBeNull();

    set({ resourceId: 'res-1' });
    await settle();
    expect(plan).toHaveBeenCalledExactlyOnceWith({
      resourceId: 'res-1',
      startDateTime: NOW.toISOString(),
      endDateTime: tonight.toISOString(),
    });
    expect(text(element)).toBe('Nobody has booked it in that time.');
    expect(choice()).toEqual({ moves: [], cancelled: 0 });
    expect(closureOutcome(choice()!)).toBeNull();
  });

  it('moves each booking where planned unless told otherwise, and counts the rest', async () => {
    plan.mockReturnValue(
      of({
        bookings: [
          fakePlannedBooking({ reservationId: 'moving', options: [roomB, huddle, desk] }),
          fakePlannedBooking({
            reservationId: 'started',
            underWay: true,
            moveTo: null,
            options: [],
          }),
          fakePlannedBooking({ reservationId: 'stuck', moveTo: null, options: [] }),
        ],
      }),
    );
    await render({ resourceId: 'res-1', start: 'now', end: tonight });

    expect([...places()[0].options].map(text)).toEqual([
      'Meeting Room B · Floor 2 · for 8',
      'Huddle Room · Floor 2 · for 4',
      'Desk 7 · Floor 2 · no Projector, Whiteboard',
      'Cancel it',
    ]);
    expect(places()[0].value).toBe('res-9');
    expect(choice()).toEqual({
      moves: [{ reservationId: 'moving', resourceId: 'res-9' }],
      cancelled: 2,
    });
    expect(closureOutcome(choice()!)).toBe('Bookings moved: 1, cancelled: 2.');

    await choose(places()[0], 'res-5');
    expect(choice()!.moves).toEqual([{ reservationId: 'moving', resourceId: 'res-5' }]);

    await choose(places()[0], '');
    expect(choice()).toEqual({ moves: [], cancelled: 3 });
  });

  it('keeps what was chosen when planned again, while that place is still on offer', async () => {
    plan.mockReturnValue(
      of({
        bookings: [
          fakePlannedBooking({ reservationId: 'one', options: [roomB, huddle] }),
          fakePlannedBooking({ reservationId: 'two', options: [roomB] }),
          fakePlannedBooking({ reservationId: 'three', options: [roomB, huddle] }),
        ],
      }),
    );
    await render({ resourceId: 'res-1', start: 'now', end: tonight });
    await choose(places()[0], 'res-7');
    await choose(places()[1], '');
    await choose(places()[2], 'res-7');

    // Longer: the huddle room isn't free for the third any more, so it goes where planned; and
    // a fourth booking is in the window now.
    plan.mockReturnValue(
      of({
        bookings: [
          fakePlannedBooking({ reservationId: 'one', options: [roomB, huddle] }),
          fakePlannedBooking({ reservationId: 'two', options: [roomB, huddle] }),
          fakePlannedBooking({ reservationId: 'three', options: [roomB] }),
          fakePlannedBooking({ reservationId: 'four', moveTo: 'res-7', options: [huddle] }),
        ],
      }),
    );
    set({ end: tomorrow });
    await settle();

    expect(plan).toHaveBeenLastCalledWith(
      expect.objectContaining({ endDateTime: tomorrow.toISOString() }),
    );
    expect(places().map((place) => place.value)).toEqual(['res-7', '', 'res-9', 'res-7']);
    expect(choice()).toEqual({
      moves: [
        { reservationId: 'one', resourceId: 'res-7' },
        { reservationId: 'three', resourceId: 'res-9' },
        { reservationId: 'four', resourceId: 'res-7' },
      ],
      cancelled: 1,
    });
  });

  it('has no choice to send while the plan for a new time is on its way', async () => {
    plan.mockReturnValue(of({ bookings: [fakePlannedBooking()] }));
    await render({ resourceId: 'res-1', start: 'now', end: tonight });
    expect(choice()).not.toBeNull();

    const later = new Subject<ClosurePlan>();
    plan.mockReturnValue(later);
    set({ end: tomorrow });
    await settle();

    expect(fixture.componentInstance.loading()).toBe(true);
    expect(choice()).toBeNull();
    expect(text(element)).toBe('Looking for bookings in that time…');

    later.next({ bookings: [] });
    await fixture.whenStable();
    expect(fixture.componentInstance.loading()).toBe(false);
    expect(choice()).toEqual({ moves: [], cancelled: 0 });
  });

  it('shows only the plan for the newest time', async () => {
    const first = new Subject<ClosurePlan>();
    plan.mockReturnValueOnce(first);
    await render({ resourceId: 'res-1', start: new Date('2026-10-07T13:00'), end: tonight });

    plan.mockReturnValueOnce(of({ bookings: [] }));
    set({ end: tomorrow });
    await settle();
    first.next({ bookings: [fakePlannedBooking()] });
    await fixture.whenStable();

    expect(plan).toHaveBeenCalledTimes(2);
    expect(plan).toHaveBeenNthCalledWith(1, {
      resourceId: 'res-1',
      startDateTime: new Date('2026-10-07T13:00').toISOString(),
      endDateTime: tonight.toISOString(),
    });
    expect(text(element)).toBe('Nobody has booked it in that time.');
  });

  it('waits for a time being typed to settle before it plans', async () => {
    // The pause is measured on the clock: let it run.
    vi.useRealTimers();
    await render({ resourceId: 'res-1', start: 'now', end: tonight }, 200);
    set({ end: new Date('2026-10-08T01:00') });
    await fixture.whenStable();
    set({ end: tomorrow });
    await fixture.whenStable();
    expect(text(element)).toBe('Looking for bookings in that time…');

    await settle(400);
    expect(plan).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ endDateTime: tomorrow.toISOString() }),
    );
  });
});
