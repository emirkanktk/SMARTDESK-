import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { ApiError } from '../../core/models/api-error.model';
import { InboxMessage } from '../../core/models/inbox.model';
import { Visit } from '../../core/models/visit.model';
import { AuthService } from '../../core/services/auth.service';
import { InboxService } from '../../core/services/inbox.service';
import { NotificationService } from '../../core/services/notification.service';
import { VisitService } from '../../core/services/visit.service';
import { ARRIVAL_CLOSES_AFTER_MS, Visitors, visitState } from './visitors';

// Local times, so what the page prints reads the same in every time zone the tests run in.
const at = (time: string, day = '09') => new Date(`2026-12-${day}T${time}`);
const iso = (time: string, day = '09') => at(time, day).toISOString();
const TOKEN = 'c'.repeat(64);

function visit(overrides: Partial<Visit> = {}): Visit {
  return {
    id: 'visit-1',
    hostId: 'me',
    visitorName: 'Ayşe Yılmaz',
    visitorCompany: 'Acme',
    expectedAt: iso('11:00'),
    note: null,
    welcomeOnLobby: false,
    createdAt: iso('08:00'),
    arrivedAt: null,
    leftAt: null,
    ...overrides,
  };
}

describe('visitState', () => {
  const now = at('10:00').getTime();

  it('is expected until a while after its time, then missed', () => {
    expect(visitState(visit(), now)).toBe('expected');
    expect(visitState(visit({ expectedAt: iso('09:00') }), now)).toBe('expected');
    const long = new Date(now - ARRIVAL_CLOSES_AFTER_MS).toISOString();
    expect(visitState(visit({ expectedAt: long }), now)).toBe('missed');
  });

  it('is here once they arrive, and left once they go', () => {
    expect(visitState(visit({ arrivedAt: iso('09:55') }), now)).toBe('here');
    expect(visitState(visit({ arrivedAt: iso('09:00'), leftAt: iso('09:50') }), now)).toBe('left');
  });
});

describe('Visitors', () => {
  const coming = visit();
  const here = visit({
    id: 'visit-2',
    visitorName: 'Mert Can',
    visitorCompany: null,
    expectedAt: iso('09:30'),
    arrivedAt: iso('09:41'),
  });
  const gone = visit({
    id: 'visit-3',
    visitorName: 'Deniz Arslan',
    expectedAt: iso('10:00', '07'),
    arrivedAt: iso('10:02', '07'),
    leftAt: iso('11:15', '07'),
  });
  const missed = visit({ id: 'visit-4', visitorName: 'Can Ak', expectedAt: iso('10:00', '05') });

  let service: {
    mine: ReturnType<typeof vi.fn>;
    onDay: ReturnType<typeof vi.fn>;
    create: ReturnType<typeof vi.fn>;
    newLink: ReturnType<typeof vi.fn>;
    record: ReturnType<typeof vi.fn>;
    cancel: ReturnType<typeof vi.fn>;
  };
  let notifications: { success: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let received: Subject<InboxMessage>;
  let isAdmin: ReturnType<typeof signal<boolean>>;
  let fixture: ComponentFixture<Visitors>;
  let element: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(at('10:00'));
    service = {
      mine: vi.fn(() => of([coming, here, gone, missed])),
      onDay: vi.fn(() =>
        of([
          { ...here, hostName: 'Lütfi Akdağ' },
          {
            ...coming,
            id: 'visit-9',
            visitorName: 'Selin Kaya',
            hostId: 'z',
            hostName: 'Zeynep Kaya',
          },
        ]),
      ),
      create: vi.fn((request) =>
        of({
          visit: visit({ id: 'visit-new', ...request }),
          link: `http://localhost:4200/visit/visit-new#${TOKEN}`,
        }),
      ),
      newLink: vi.fn(() =>
        of({ visit: coming, link: `http://localhost:4200/visit/visit-1#${'d'.repeat(64)}` }),
      ),
      record: vi.fn((id: string, step: string) =>
        of(
          step === 'arrived'
            ? { ...coming, arrivedAt: iso('10:00') }
            : { ...here, leftAt: iso('10:00') },
        ),
      ),
      cancel: vi.fn(() => of(undefined)),
    };
    notifications = { success: vi.fn(), error: vi.fn() };
    received = new Subject<InboxMessage>();
    isAdmin = signal(false);
    TestBed.configureTestingModule({
      providers: [
        { provide: VisitService, useValue: service },
        { provide: NotificationService, useValue: notifications },
        { provide: InboxService, useValue: { received$: received.asObservable() } },
        { provide: AuthService, useValue: { isAdmin } },
      ],
    });
  });

  afterEach(() => {
    fixture?.destroy();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(Visitors);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  const text = (node: Element) => node.textContent!.replace(/\s+/g, ' ').trim();
  // Name, time and state are lines of their own.
  const rows = (section: string) =>
    [...element.querySelectorAll(`section[aria-labelledby="${section}"] .visit`)].map((li) =>
      [...li.querySelector('.what')!.children].map((line) => text(line)).join(' '),
    );
  const button = (label: string, within: ParentNode = element) =>
    [...within.querySelectorAll('button')].find((b) => text(b) === label) as HTMLButtonElement;
  const input = (id: string) => element.querySelector(`#${id}`) as HTMLInputElement;
  const type = (id: string, value: string) => {
    const field = input(id);
    field.value = value;
    field.dispatchEvent(new Event('input'));
  };

  it('lists who is coming or here, soonest first, and past visits apart', async () => {
    await render();

    expect(rows('upcoming-heading')).toEqual([
      'Mert Can Wed 9 Dec, 09:30 Here since 09:41',
      'Ayşe Yılmaz · Acme Wed 9 Dec, 11:00 Expected',
    ]);
    expect(rows('past-heading')).toEqual([
      'Deniz Arslan · Acme Mon 7 Dec, 10:00 Left at 11:15',
      "Can Ak · Acme Sat 5 Dec, 10:00 Didn't come",
    ]);
    expect(element.querySelector('[role="tablist"]')).toBeNull();
  });

  it('registers a visitor and shows their link once, with its code', async () => {
    await render();

    type('visitor-name', '  Selin Kaya ');
    type('visitor-company', ' ');
    type('visitor-time', '2026-12-10T14:30');
    type('visitor-note', ' Gate B ');
    (element.querySelector('input[type="checkbox"]') as HTMLInputElement).click();
    (element.querySelector('form button[type="submit"]') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(service.create).toHaveBeenCalledWith({
      visitorName: 'Selin Kaya',
      visitorCompany: null,
      expectedAt: at('14:30', '10').toISOString(),
      note: 'Gate B',
      welcomeOnLobby: true,
    });
    const card = element.querySelector('.invitation')!;
    expect(text(card.querySelector('h3')!)).toBe('Invitation for Selin Kaya');
    expect((card.querySelector('input.link') as HTMLInputElement).value).toBe(
      `http://localhost:4200/visit/visit-new#${TOKEN}`,
    );
    expect(card.querySelector('app-qr-code svg')).not.toBeNull();
    expect(rows('upcoming-heading')).toContain('Selin Kaya Thu 10 Dec, 14:30 Expected');
    expect(input('visitor-name').value).toBe('');

    button('Close', card).click();
    await fixture.whenStable();
    expect(element.querySelector('.invitation')).toBeNull();
  });

  it('asks for a name, and shows what the server says is wrong', async () => {
    await render();

    (element.querySelector('form button[type="submit"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(service.create).not.toHaveBeenCalled();
    expect(text(element.querySelector('#visitor-name-error')!)).toBe("Write the visitor's name.");

    service.create.mockReturnValue(
      throwError(
        () =>
          new ApiError(400, 'Bad Request', undefined, {
            ExpectedAt: ['That time has passed.'],
          }),
      ),
    );
    type('visitor-name', 'Selin');
    (element.querySelector('form button[type="submit"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(text(element.querySelector('.form .alert-error')!)).toBe('That time has passed.');
  });

  it('lets a visitor in and out, makes a new link, and calls a visit off', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await render();
    const [hereRow, comingRow] = [
      ...element.querySelectorAll('section[aria-labelledby="upcoming-heading"] .visit'),
    ];

    button('Left', hereRow).click();
    await fixture.whenStable();
    expect(service.record).toHaveBeenCalledWith('visit-2', 'left');
    expect(rows('past-heading')[0]).toBe('Mert Can Wed 9 Dec, 09:30 Left at 10:00');

    button('New link', comingRow).click();
    await fixture.whenStable();
    expect(service.newLink).toHaveBeenCalledWith('visit-1');
    expect((element.querySelector('.invitation input.link') as HTMLInputElement).value).toContain(
      'd'.repeat(64),
    );

    button('Arrived', comingRow).click();
    await fixture.whenStable();
    expect(service.record).toHaveBeenCalledWith('visit-1', 'arrived');
    expect(rows('upcoming-heading')).toEqual([
      'Ayşe Yılmaz · Acme Wed 9 Dec, 11:00 Here since 10:00',
    ]);
  });

  it('calls a visit off once it is confirmed', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    await render();
    const comingRow = element.querySelectorAll(
      'section[aria-labelledby="upcoming-heading"] .visit',
    )[1];

    button('Call off', comingRow).click();
    expect(service.cancel).not.toHaveBeenCalled();

    confirm.mockReturnValue(true);
    button('Call off', comingRow).click();
    await fixture.whenStable();
    expect(service.cancel).toHaveBeenCalledWith('visit-1');
    expect(rows('upcoming-heading')).toEqual(['Mert Can Wed 9 Dec, 09:30 Here since 09:41']);
    expect(notifications.success).toHaveBeenCalledWith("Ayşe Yılmaz's visit was called off.");
  });

  it('asks again when a visitor of theirs arrives', async () => {
    await render();
    expect(service.mine).toHaveBeenCalledTimes(1);

    received.next({ kind: 'MeetingInvitation' } as InboxMessage);
    received.next({ kind: 'VisitorArrived' } as InboxMessage);

    expect(service.mine).toHaveBeenCalledTimes(2);
  });

  it("shows Admins reception: everyone's visitors today, with their hosts", async () => {
    isAdmin.set(true);
    await render();

    const tabs = [...element.querySelectorAll('[role="tab"]')];
    expect(tabs.map((tab) => text(tab))).toEqual(['My visitors', 'Reception today']);
    (tabs[1] as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(service.onDay).toHaveBeenCalledWith(null, expect.any(String));
    expect(rows('reception-heading')).toEqual([
      'Mert Can Wed 9 Dec, 09:30 · guest of Lütfi Akdağ Here since 09:41',
      'Selin Kaya · Acme Wed 9 Dec, 11:00 · guest of Zeynep Kaya Expected',
    ]);
    // Reception lets them in and out; links and calling off are their hosts'.
    const second = element.querySelectorAll('.visit')[1];
    expect(button('Arrived', second)).toBeDefined();
    expect(button('Call off', second)).toBeUndefined();
  });
});
