import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { ApiError } from '../../core/models/api-error.model';
import { IssueReport } from '../../core/models/issue.model';
import { ResourceBlock } from '../../core/models/resource-block.model';
import { IssueService } from '../../core/services/issue.service';
import { NotificationService } from '../../core/services/notification.service';
import { ReservationHubService } from '../../core/services/reservation-hub.service';
import { ResourceBlockService } from '../../core/services/resource-block.service';
import { fakeMoveOption, fakePlannedBooking } from '../../../testing/closure-plan-fixtures';
import { fakeIssue } from '../../../testing/issue-fixtures';
import { fakeObjectUrls } from '../../../testing/object-urls';
import { CLOSURE_PLAN_DEBOUNCE } from '../resource-blocks/closure-bookings/closure-bookings';
import { Issues } from './issues';

// Local times, so what the screen prints reads the same in every time zone the tests run in.
const at = (local: string) => new Date(`2026-10-07T${local}`);
const iso = (local: string) => at(local).toISOString();

describe('Issues', () => {
  let getAll: ReturnType<typeof vi.fn>;
  let updateStatus: ReturnType<typeof vi.fn>;
  let getPhoto: ReturnType<typeof vi.fn>;
  let getBlocks: ReturnType<typeof vi.fn>;
  let create: ReturnType<typeof vi.fn>;
  let remove: ReturnType<typeof vi.fn>;
  let plan: ReturnType<typeof vi.fn>;
  let success: ReturnType<typeof vi.fn>;
  let error: ReturnType<typeof vi.fn>;
  let confirm: ReturnType<typeof vi.fn>;
  let reported: Subject<IssueReport>;
  let updated: Subject<IssueReport>;
  let fixture: ComponentFixture<Issues>;
  let element: HTMLElement;

  const dirty = fakeIssue({
    id: 'dirty',
    resourceId: 'res-2',
    resourceName: 'Board Room',
    category: 'Cleaning',
    description: 'Coffee on the table',
    createdAt: iso('11:00'),
  });
  const noAir = fakeIssue({
    id: 'no-air',
    category: 'AirConditioning',
    description: 'Too hot to sit in',
    isBlocking: true,
    reportedByName: 'Ayşe Yılmaz',
    createdAt: iso('10:00'),
  });
  const fixedTv = fakeIssue({
    id: 'fixed',
    status: 'Resolved',
    createdAt: iso('08:00'),
    resolvedAt: iso('09:15'),
  });

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(at('12:00'));
    getAll = vi.fn(() => of([fixedTv, dirty, noAir]));
    updateStatus = vi.fn((id: string, status: string) =>
      of({ ...[fixedTv, dirty, noAir].find((i) => i.id === id)!, status }),
    );
    getPhoto = vi.fn(() => of(new Blob(['png'], { type: 'image/png' })));
    getBlocks = vi.fn(() => of([]));
    create = vi.fn(
      (request: {
        resourceId: string;
        startDateTime: string;
        endDateTime: string;
        reason: string;
      }) =>
        of({ id: 'blk-1', resourceName: 'Meeting Room A', createdByUserId: 'u-admin', ...request }),
    );
    remove = vi.fn(() => of(undefined));
    plan = vi.fn(() => of({ bookings: [] }));
    success = vi.fn();
    error = vi.fn();
    confirm = vi.fn(() => true);
    vi.stubGlobal('confirm', confirm);
    reported = new Subject();
    updated = new Subject();

    TestBed.configureTestingModule({
      providers: [
        { provide: IssueService, useValue: { getAll, updateStatus, getPhoto } },
        { provide: ResourceBlockService, useValue: { getBlocks, create, delete: remove, plan } },
        // Planned at once: no typing to wait for here.
        { provide: CLOSURE_PLAN_DEBOUNCE, useValue: 0 },
        {
          provide: ReservationHubService,
          useValue: {
            issueReported$: reported,
            issueUpdated$: updated,
            reconnected$: new Subject(),
          },
        },
        { provide: NotificationService, useValue: { success, error } },
      ],
    });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(Issues);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  const text = (el: Element) => el.textContent!.replace(/\s+/g, ' ').trim();
  const cards = () => [...element.querySelectorAll('.issue')];
  const titles = () => cards().map((card) => text(card.querySelector('.what')!));
  const card = (title: string) => cards().find((c) => text(c.querySelector('.what')!) === title)!;
  const button = (scope: Element, label: string) =>
    [...scope.querySelectorAll<HTMLButtonElement>('button')].find((b) => text(b) === label);

  async function select(id: string, value: string): Promise<void> {
    const box = element.querySelector<HTMLSelectElement>(`#${id}`)!;
    box.value = value;
    box.dispatchEvent(new Event('change'));
    await fixture.whenStable();
  }

  async function click(target: HTMLElement): Promise<void> {
    target.click();
    await fixture.whenStable();
  }

  /** The closing form plans for the bookings whenever its end moves, after a pause: here none. */
  async function planned(): Promise<void> {
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
  }

  it('lists what is still to fix, the unusable first, with who reported it and when', async () => {
    await render();

    expect(titles()).toEqual(['Air conditioning · Meeting Room A', 'Cleaning · Board Room']);
    const first = cards()[0];
    expect(text(first.querySelector('.description')!)).toBe('Too hot to sit in');
    expect(text(first.querySelector('.meta')!)).toBe('Reported by Ayşe Yılmaz · 10:00');
    expect(first.querySelector('.blocking-badge')).not.toBeNull();
    expect(text(element.querySelector('.summary')!)).toBe('2 open, 0 in progress');
  });

  it('says a report came from the door without an account, naming nobody', async () => {
    getAll.mockReturnValue(of([{ ...dirty, reportedByUserId: null, reportedByName: null }, noAir]));
    await render();

    expect(text(cards()[1].querySelector('.meta')!)).toBe(
      'Reported at the door, without an account · 11:00',
    );
  });

  it('shows the resolved ones, or one resource, when asked', async () => {
    await render();

    await select('issue-status', 'Resolved');
    expect(titles()).toEqual(['Screen or TV · Meeting Room A']);
    expect(text(cards()[0].querySelector('.meta')!)).toBe(
      'Reported by Zeynep Kaya · 08:00 · resolved 09:15',
    );
    expect(button(cards()[0], 'Mark resolved')).toBeUndefined();

    await select('issue-status', 'all');
    await select('issue-resource', 'res-2');
    expect(titles()).toEqual(['Cleaning · Board Room']);
  });

  it('takes a report up, and resolves it once the user says so', async () => {
    await render();
    const room = 'Air conditioning · Meeting Room A';

    await click(button(card(room), 'Start on it')!);
    expect(updateStatus).toHaveBeenCalledWith('no-air', 'InProgress');
    expect(text(card(room).querySelector('.status')!)).toBe('In progress');

    confirm.mockReturnValueOnce(false);
    await click(button(card(room), 'Mark resolved')!);
    expect(updateStatus).toHaveBeenCalledTimes(1);

    await click(button(card(room), 'Mark resolved')!);
    expect(confirm).toHaveBeenLastCalledWith(
      "Mark the problem with Meeting Room A resolved? Whoever reported it is told, and it can't be opened again.",
    );
    expect(updateStatus).toHaveBeenLastCalledWith('no-air', 'Resolved');
    expect(success).toHaveBeenCalledWith('The problem with Meeting Room A is resolved.');
    expect(titles()).toEqual(['Cleaning · Board Room']);
  });

  it('says why when a report was resolved meanwhile, and loads the list again', async () => {
    updateStatus.mockReturnValue(
      throwError(
        () =>
          new ApiError(409, 'Conflict', 'This report is already resolved.', {}, 'issue-resolved'),
      ),
    );
    await render();

    await click(button(cards()[0], 'Start on it')!);

    expect(error).toHaveBeenCalledWith('This report is already resolved.');
    expect(getAll).toHaveBeenCalledTimes(2);
  });

  it('follows reports made and moved elsewhere, as they happen', async () => {
    await render();

    reported.next(
      fakeIssue({
        id: 'new',
        category: 'Projector',
        resourceName: 'Studio',
        createdAt: iso('11:59'),
      }),
    );
    updated.next({ ...dirty, status: 'Resolved', resolvedAt: iso('11:58') });
    await fixture.whenStable();

    expect(titles()).toEqual(['Air conditioning · Meeting Room A', 'Projector · Studio']);
  });

  it('says when there is nothing to fix, and offers a retry when loading fails', async () => {
    getAll.mockReturnValue(of([fixedTv]));
    await render();
    expect(text(element.querySelector('.empty')!)).toContain('Nothing to fix.');

    getAll.mockReturnValue(throwError(() => new ApiError(0, 'Unknown')));
    await render();
    expect(element.textContent).toContain('The reported problems could not be loaded.');
    getAll.mockReturnValue(of([noAir]));
    await click(button(element, 'Try again')!);
    expect(titles()).toEqual(['Air conditioning · Meeting Room A']);
  });

  it('shows the photo of a report that has one, opening the whole picture', async () => {
    const urls = fakeObjectUrls();
    getAll.mockReturnValue(of([{ ...noAir, hasPhoto: true }]));
    await render();

    expect(getPhoto).toHaveBeenCalledWith('no-air');
    const link = element.querySelector<HTMLAnchorElement>('app-issue-photo a')!;
    expect(link.getAttribute('href')).toBe('blob:test-1');
    expect(link.target).toBe('_blank');
    expect(link.getAttribute('aria-label')).toBe(
      'Photo of the problem with Meeting Room A, opens in a new tab',
    );
    fixture.destroy();
    expect(urls.revoked).toEqual(['blob:test-1']);
    urls.restore();
  });

  describe('taking a resource out of use (ADR-0038)', () => {
    const room = 'Air conditioning · Meeting Room A';

    async function openForm(): Promise<HTMLElement> {
      await render();
      await click(button(card(room), 'Take it out of use')!);
      await planned();
      return card(room).querySelector<HTMLElement>('app-take-out-of-use')!;
    }

    it('closes it until the end of today, moving its bookings where planned', async () => {
      plan.mockReturnValue(
        of({
          bookings: [
            fakePlannedBooking({
              reservationId: 'a',
              startDateTime: iso('11:30'),
              endDateTime: iso('12:30'),
              underWay: true,
              moveTo: null,
              options: [],
            }),
            fakePlannedBooking({
              reservationId: 'b',
              startDateTime: iso('15:00'),
              endDateTime: iso('16:00'),
              note: 'Sprint review',
            }),
            fakePlannedBooking({
              reservationId: 'c',
              userDisplayName: null,
              startDateTime: iso('17:00'),
              endDateTime: iso('18:00'),
              moveTo: null,
              options: [],
            }),
          ],
        }),
      );
      const form = await openForm();

      expect(plan).toHaveBeenCalledWith({
        resourceId: 'res-1',
        startDateTime: at('12:00').toISOString(),
        endDateTime: new Date('2026-10-08T00:00').toISOString(),
      });
      expect(text(form.querySelector('.impact')!)).toBe('Closed until Thu 8 Oct, 00:00.');
      expect(text(form.querySelector('app-closure-bookings .summary')!)).toBe(
        'Bookings in that time: 3. Each moves to the place chosen for it, or is cancelled; everyone on them is told where and why.',
      );
      const rows = [...form.querySelectorAll('.booking')].map((row) =>
        [...row.querySelectorAll('.when, .who, .fate, .place')].map(text),
      );
      expect(rows).toEqual([
        ['Wed 7 Oct, 11:30-12:30', 'Zeynep Kaya', 'Under way: cancelled'],
        [
          'Wed 7 Oct, 15:00-16:00',
          'Zeynep Kaya · Sprint review',
          'Meeting Room B · Floor 2 · for 8 Cancel it',
        ],
        ['Wed 7 Oct, 17:00-18:00', 'Someone', 'Nowhere like it is free: cancelled'],
      ]);
      expect(form.querySelector<HTMLInputElement>('#close-reason')!.value).toBe(
        'Air conditioning: Too hot to sit in',
      );

      form.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();

      expect(create).toHaveBeenCalledWith({
        resourceId: 'res-1',
        startDateTime: expect.any(String),
        endDateTime: new Date('2026-10-08T00:00').toISOString(),
        reason: 'Air conditioning: Too hot to sit in',
        moves: [{ reservationId: 'b', resourceId: 'res-9' }],
        cancelReservations: true,
      });
      expect(success).toHaveBeenCalledWith(
        'Meeting Room A is closed until Thu 8 Oct, 00:00. Bookings moved: 1, cancelled: 2.',
      );
      expect(text(card(room).querySelector('.closed')!)).toBe(
        'Closed until Thu 8 Oct, 00:00: Air conditioning: Too hot to sit in',
      );
      expect(button(card(room), 'Open it again')).toBeDefined();
    });

    it('moves a booking elsewhere, or cancels it, when the user says so', async () => {
      plan.mockReturnValue(
        of({
          bookings: [
            fakePlannedBooking({
              reservationId: 'b',
              startDateTime: iso('15:00'),
              endDateTime: iso('16:00'),
              options: [
                fakeMoveOption(),
                fakeMoveOption({
                  id: 'res-7',
                  name: 'Huddle Room',
                  capacity: 4,
                  missingFeatures: ['Projector'],
                }),
              ],
            }),
          ],
        }),
      );
      const form = await openForm();
      const place = form.querySelector<HTMLSelectElement>('select.place')!;
      expect(place.getAttribute('aria-label')).toBe(
        "Where Zeynep Kaya's booking of Wed 7 Oct, 15:00-16:00 goes",
      );
      expect([...place.options].map((option) => text(option))).toEqual([
        'Meeting Room B · Floor 2 · for 8',
        'Huddle Room · Floor 2 · for 4 · no Projector',
        'Cancel it',
      ]);

      place.value = 'res-7';
      place.dispatchEvent(new Event('change'));
      form.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      expect(create).toHaveBeenLastCalledWith(
        expect.objectContaining({
          moves: [{ reservationId: 'b', resourceId: 'res-7' }],
          cancelReservations: false,
        }),
      );
      expect(success).toHaveBeenLastCalledWith(
        'Meeting Room A is closed until Thu 8 Oct, 00:00. Bookings moved: 1, cancelled: 0.',
      );
    });

    it('cancels nothing when nobody has booked it, for as long as chosen', async () => {
      const form = await openForm();
      expect(text(form.querySelector('app-closure-bookings')!)).toBe(
        'Nobody has booked it in that time.',
      );

      form.querySelector<HTMLInputElement>('input[value="week"]')!.click();
      await planned();
      expect(text(form.querySelector('.impact')!)).toBe('Closed until Thu 15 Oct, 00:00.');
      expect(plan).toHaveBeenLastCalledWith(
        expect.objectContaining({ endDateTime: new Date('2026-10-15T00:00').toISOString() }),
      );

      form.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();

      expect(create).toHaveBeenCalledWith(
        expect.objectContaining({
          endDateTime: new Date('2026-10-15T00:00').toISOString(),
          moves: [],
          cancelReservations: false,
        }),
      );
      expect(success).toHaveBeenCalledWith('Meeting Room A is closed until Thu 15 Oct, 00:00.');
    });

    it('waits for the plan before it can be closed, and offers a retry when it fails', async () => {
      plan.mockReturnValue(throwError(() => new ApiError(0, 'Network error')));
      const form = await openForm();

      expect(text(form.querySelector('app-closure-bookings [role="alert"]')!)).toBe(
        'The bookings in that time could not be looked up. Try again',
      );
      plan.mockReturnValue(of({ bookings: [fakePlannedBooking()] }));
      await click(button(form, 'Try again')!);
      await planned();
      expect(form.querySelectorAll('.booking')).toHaveLength(1);

      // While a new end is planned for, nothing can be saved.
      const later = new Subject<never>();
      plan.mockReturnValue(later);
      form.querySelector<HTMLInputElement>('input[value="tomorrow"]')!.click();
      await planned();
      expect(text(form.querySelector('app-closure-bookings')!)).toBe(
        'Looking for bookings in that time…',
      );
      expect(button(form, 'Close it')!.disabled).toBe(true);
    });

    it('says why it could not be closed, and plans again', async () => {
      const reason =
        "A booking can't move to Meeting Room B any more: it's no longer free or right for it. See where the bookings go now, and try again.";
      create.mockReturnValue(
        throwError(() => new ApiError(409, 'Conflict', reason, {}, 'block-move-unavailable')),
      );
      plan.mockReturnValue(of({ bookings: [fakePlannedBooking()] }));
      const form = await openForm();
      plan.mockClear();

      form.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      await planned();

      expect(text(form.querySelector('.close-form > [role="alert"]')!)).toBe(reason);
      expect(plan).toHaveBeenCalledTimes(1);
      expect(card(room).querySelector('.closed')).toBeNull();
    });

    it('offers to open it again once its problem is resolved, without doing it unasked', async () => {
      getBlocks.mockReturnValue(
        of([
          {
            id: 'blk-7',
            resourceId: 'res-1',
            resourceName: 'Meeting Room A',
            startDateTime: iso('11:00'),
            endDateTime: new Date('2026-10-08T00:00').toISOString(),
            reason: 'Air conditioning: Too hot to sit in',
            createdByUserId: 'u-admin',
          },
        ]),
      );
      await render();

      // Resolved, but kept closed: another problem there may need it.
      confirm.mockReturnValueOnce(true).mockReturnValueOnce(false);
      await click(button(card(room), 'Mark resolved')!);
      expect(confirm).toHaveBeenLastCalledWith(
        'Meeting Room A is still closed until Thu 8 Oct, 00:00. Open it for booking again now?',
      );
      expect(remove).not.toHaveBeenCalled();

      // Another report on it, resolved and opened again.
      const tv: IssueReport = { ...noAir, id: 'tv', category: 'Display', status: 'Open' };
      updateStatus.mockReturnValue(of({ ...tv, status: 'Resolved' }));
      updated.next(tv);
      await fixture.whenStable();
      confirm.mockReturnValue(true);
      await click(button(card('Screen or TV · Meeting Room A'), 'Mark resolved')!);
      expect(remove).toHaveBeenCalledWith('blk-7');
    });

    it('opens a closed resource again, once the user says so', async () => {
      const block: ResourceBlock = {
        id: 'blk-9',
        resourceId: 'res-1',
        resourceName: 'Meeting Room A',
        startDateTime: iso('11:00'),
        endDateTime: new Date('2026-10-08T00:00').toISOString(),
        reason: 'Air conditioning: Too hot to sit in',
        createdByUserId: 'u-admin',
      };
      getBlocks.mockReturnValue(of([block]));
      await render();

      expect(button(card(room), 'Take it out of use')).toBeUndefined();
      await click(button(card(room), 'Open it again')!);

      expect(remove).toHaveBeenCalledWith('blk-9');
      expect(success).toHaveBeenCalledWith('Meeting Room A can be booked again.');
      expect(card(room).querySelector('.closed')).toBeNull();
      expect(button(card(room), 'Take it out of use')).toBeDefined();
    });
  });
});
