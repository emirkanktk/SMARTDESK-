import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import { NotificationPreferences } from '../../../core/models/notification-preferences.model';
import { NotificationPreferencesService } from '../../../core/services/notification-preferences.service';
import { NotificationService } from '../../../core/services/notification.service';
import { NotificationPreferencesCard } from './notification-preferences';

describe('NotificationPreferencesCard', () => {
  const everything: NotificationPreferences = {
    morningSummary: true,
    reminders: true,
    meetings: true,
    bookings: true,
    visitors: true,
    announcements: true,
    quietFrom: null,
    quietUntil: null,
    summaryAt: '08:30:00',
    timeZone: 'Europe/Istanbul',
  };
  let service: { get: ReturnType<typeof vi.fn>; save: ReturnType<typeof vi.fn> };
  let success: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<NotificationPreferencesCard>;
  let element: HTMLElement;

  async function render(saved: NotificationPreferences = everything): Promise<void> {
    service.get.mockReturnValue(of(saved));
    fixture = TestBed.createComponent(NotificationPreferencesCard);
    element = fixture.nativeElement;
    await fixture.whenStable();
  }

  beforeEach(async () => {
    service = {
      get: vi.fn(),
      save: vi.fn((request: Partial<NotificationPreferences>) => of({ ...everything, ...request })),
    };
    success = vi.fn();
    await TestBed.configureTestingModule({
      imports: [NotificationPreferencesCard],
      providers: [
        { provide: NotificationPreferencesService, useValue: service },
        { provide: NotificationService, useValue: { success, error: vi.fn() } },
      ],
    }).compileComponents();
  });

  /** The checkbox whose label is `name`. */
  const checkbox = (name: string) =>
    Array.from(element.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')).find(
      (input) => input.closest('label')!.querySelector('.name')!.textContent!.trim() === name,
    )!;

  async function toggle(name: string): Promise<void> {
    checkbox(name).click();
    await fixture.whenStable();
  }

  async function type(selector: string, value: string): Promise<void> {
    const input = element.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  const saveButton = () => element.querySelector<HTMLButtonElement>('button[type="submit"]')!;

  it('lists every kind as on, says when the summary comes, and has nothing to save yet', async () => {
    await render();

    const names = Array.from(element.querySelectorAll('.kinds .name')).map((n) =>
      n.textContent!.trim(),
    );
    expect(names).toEqual([
      'Morning summary',
      'Reminders',
      'Meetings',
      'Your bookings',
      'Visitors',
      'Announcements',
    ]);
    expect(
      Array.from(element.querySelectorAll<HTMLInputElement>('.kinds input')).every(
        (i) => i.checked,
      ),
    ).toBe(true);
    expect(element.textContent).toContain('Each working day at 08:30');
    expect(element.textContent).toContain('Europe/Istanbul');
    expect(element.querySelector('#quiet-from')).toBeNull();
    expect(saveButton().disabled).toBe(true);
  });

  it('saves a kind turned off, and every other choice as it was', async () => {
    await render();

    await toggle('Meetings');
    expect(saveButton().disabled).toBe(false);
    await submit();

    expect(service.save).toHaveBeenCalledWith({
      morningSummary: true,
      reminders: true,
      meetings: false,
      bookings: true,
      visitors: true,
      announcements: true,
      quietFrom: null,
      quietUntil: null,
    });
    expect(success).toHaveBeenCalledWith('Your notification choices are saved.');
    expect(checkbox('Meetings').checked).toBe(false);
    expect(saveButton().disabled).toBe(true);
  });

  it('offers the night as quiet hours, and saves the ones chosen', async () => {
    await render();

    await toggle('Quiet hours');
    expect(element.querySelector<HTMLInputElement>('#quiet-from')!.value).toBe('22:00');
    expect(element.querySelector<HTMLInputElement>('#quiet-until')!.value).toBe('07:00');
    await type('#quiet-until', '06:30');
    await submit();

    expect(service.save).toHaveBeenCalledWith(
      expect.objectContaining({ quietFrom: '22:00', quietUntil: '06:30' }),
    );
  });

  it('shows saved quiet hours, and turning them off saves none', async () => {
    await render({ ...everything, quietFrom: '20:00:00', quietUntil: '08:00:00' });

    expect(checkbox('Quiet hours').checked).toBe(true);
    expect(element.querySelector<HTMLInputElement>('#quiet-from')!.value).toBe('20:00');
    await toggle('Quiet hours');
    await submit();

    expect(service.save).toHaveBeenCalledWith(
      expect.objectContaining({ quietFrom: null, quietUntil: null }),
    );
  });

  it('keeps quiet hours on the quarter hour, and not empty', async () => {
    await render();
    await toggle('Quiet hours');

    await type('#quiet-from', '22:10');
    await submit();
    expect(element.querySelector('#quiet-from-error')!.textContent).toContain('quarter hour');

    await type('#quiet-from', '07:00');
    await submit();
    expect(element.querySelector('#quiet-until-error')!.textContent).toContain(
      "can't start and end at the same time",
    );
    expect(service.save).not.toHaveBeenCalled();
  });

  it("puts the server's reasons next to the times", async () => {
    await render();
    service.save.mockReturnValue(
      throwError(
        () =>
          new ApiError(400, 'Invalid', null, {
            QuietFrom: ['Quiet hours need a start and an end.'],
          }),
      ),
    );
    await toggle('Quiet hours');
    await submit();

    expect(element.querySelector('#quiet-from-error')!.textContent).toContain(
      'Quiet hours need a start and an end.',
    );
  });

  it('says when the choices could not be loaded, and tries again', async () => {
    service.get.mockReturnValueOnce(throwError(() => new ApiError(500, 'Oops')));
    fixture = TestBed.createComponent(NotificationPreferencesCard);
    element = fixture.nativeElement;
    await fixture.whenStable();

    expect(element.querySelector('[role="alert"]')!.textContent).toContain('could not be loaded');
    service.get.mockReturnValue(of(everything));
    element.querySelector<HTMLButtonElement>('.load-error button')!.click();
    await fixture.whenStable();

    expect(element.querySelectorAll('.kinds input')).toHaveLength(6);
  });
});
