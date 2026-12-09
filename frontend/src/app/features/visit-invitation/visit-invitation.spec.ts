import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { ApiError } from '../../core/models/api-error.model';
import { VisitInvitation as Invitation } from '../../core/models/visit.model';
import { VisitService } from '../../core/services/visit.service';
import { VisitInvitation, invitationStage } from './visit-invitation';

// Local times, so what the page prints reads the same in every time zone the tests run in.
const at = (time: string) => new Date(`2026-12-09T${time}`);
const iso = (time: string) => at(time).toISOString();
const TOKEN = 'e'.repeat(64);

function invitation(overrides: Partial<Invitation> = {}): Invitation {
  return {
    visitorName: 'Ayşe Yılmaz',
    visitorCompany: 'Acme',
    hostName: 'Lütfi Akdağ',
    expectedAt: iso('11:00'),
    note: 'Gate B, then the third floor.',
    now: iso('10:00'),
    arrivalOpensAt: iso('09:00'),
    arrivalClosesAt: iso('23:00'),
    arrivedAt: null,
    leftAt: null,
    ...overrides,
  };
}

describe('invitationStage', () => {
  it('opens around the time of the visit, then follows the visitor in and out', () => {
    expect(invitationStage(invitation(), at('08:59').getTime())).toBe('early');
    expect(invitationStage(invitation(), at('09:00').getTime())).toBe('open');
    expect(invitationStage(invitation(), at('23:00').getTime())).toBe('late');
    expect(invitationStage(invitation({ arrivedAt: iso('10:00') }), 0)).toBe('here');
    expect(invitationStage(invitation({ arrivedAt: iso('10:00'), leftAt: iso('12:00') }), 0)).toBe(
      'gone',
    );
  });
});

describe('VisitInvitation', () => {
  let service: {
    invitation: ReturnType<typeof vi.fn>;
    invitationStep: ReturnType<typeof vi.fn>;
  };
  let fixture: ComponentFixture<VisitInvitation>;
  let element: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(at('10:00'));
    window.history.replaceState(null, '', `/visit/visit-1#${TOKEN}`);
    service = {
      invitation: vi.fn(() => of(invitation())),
      invitationStep: vi.fn((id: string, token: string, step: string) =>
        of(
          step === 'arrived'
            ? invitation({ arrivedAt: iso('10:00') })
            : invitation({ arrivedAt: iso('10:00'), leftAt: iso('12:00') }),
        ),
      ),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: VisitService, useValue: service },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ visitId: 'visit-1' }) } },
        },
      ],
    });
  });

  afterEach(() => {
    fixture?.destroy();
    vi.useRealTimers();
    window.history.replaceState(null, '', '/');
  });

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(VisitInvitation);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  const text = (node: Element = element.querySelector('main')!) =>
    node.textContent!.replace(/\s+/g, ' ').trim();
  // Each line of the welcome is a paragraph of its own.
  const lines = (selector: string) =>
    [...element.querySelector(selector)!.children].map((line) => text(line)).join(' ');
  const button = (label: string) =>
    [...element.querySelectorAll('button')].find((b) => text(b) === label) as HTMLButtonElement;

  it('shows whose guest they are, when, and the note, with the token from its link', async () => {
    await render();

    expect(service.invitation).toHaveBeenCalledWith('visit-1', TOKEN);
    expect(text(element.querySelector('h1')!)).toBe('Hello, Ayşe Yılmaz');
    expect(text(element.querySelector('.host')!)).toBe('Lütfi Akdağ is expecting you');
    expect(text(element.querySelector('.when')!)).toBe('Wednesday 9 December, 11:00');
    expect(text(element.querySelector('.note')!)).toContain('Gate B, then the third floor.');
    // It stays in the address, so the page opens again.
    expect(window.location.hash).toBe(`#${TOKEN}`);
  });

  it('says they are here, then that they are leaving', async () => {
    await render();

    button("I'm here").click();
    await fixture.whenStable();
    expect(service.invitationStep).toHaveBeenCalledWith('visit-1', TOKEN, 'arrived');
    expect(lines('.welcome')).toBe("Welcome! Lütfi Akdağ knows you're here, since 10:00.");

    button("I'm leaving").click();
    await fixture.whenStable();
    expect(service.invitationStep).toHaveBeenCalledWith('visit-1', TOKEN, 'left');
    expect(lines('.welcome')).toBe('Goodbye, and thank you for coming. You left at 12:00.');
  });

  it('keeps "I\'m here" shut until its time, by the server\'s clock, and opens it then', async () => {
    service.invitation.mockReturnValue(
      of(invitation({ now: iso('08:30'), arrivalOpensAt: iso('09:00') })),
    );
    await render();

    expect(button("I'm here").disabled).toBe(true);
    expect(text()).toContain("You can say you're here from Wednesday 9 December, 09:00.");

    vi.advanceTimersByTime(30 * 60_000);
    fixture.detectChanges();
    expect(button("I'm here").disabled).toBe(false);
  });

  it('says when the time has passed', async () => {
    service.invitation.mockReturnValue(of(invitation({ now: iso('23:30') })));
    await render();

    expect(button("I'm here")).toBeUndefined();
    expect(text()).toContain('The time of your visit has passed.');
  });

  it('shows what the server says when it refuses', async () => {
    service.invitationStep.mockReturnValue(
      throwError(() => new ApiError(409, 'Conflict', "It's too early to say you've arrived.")),
    );
    await render();

    button("I'm here").click();
    await fixture.whenStable();
    expect(text(element.querySelector('.step [role="alert"]')!)).toBe(
      "It's too early to say you've arrived.",
    );
  });

  it('says the invitation is no longer valid when its link is not', async () => {
    service.invitation.mockReturnValue(throwError(() => new ApiError(404, 'Not Found')));
    await render();

    expect(text()).toContain("This invitation isn't valid any more.");
  });

  it('asks nothing without a token', async () => {
    window.history.replaceState(null, '', '/visit/visit-1');
    await render();

    expect(service.invitation).not.toHaveBeenCalled();
    expect(text()).toContain('This page opens from the invitation link you were sent.');
  });
});
