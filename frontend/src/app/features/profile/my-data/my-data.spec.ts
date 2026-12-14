import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import { NotificationService } from '../../../core/services/notification.service';
import { PersonalDataService } from '../../../core/services/personal-data.service';
import { fakeObjectUrls } from '../../../../testing/object-urls';
import { MyData } from './my-data';

describe('MyData', () => {
  let download: ReturnType<typeof vi.fn>;
  let success: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<MyData>;
  let element: HTMLElement;

  beforeEach(async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 14, 10, 30));
    download = vi.fn(() => of(new Blob(['{}'], { type: 'application/json' })));
    success = vi.fn();
    await TestBed.configureTestingModule({
      imports: [MyData],
      providers: [
        { provide: PersonalDataService, useValue: { download } },
        { provide: NotificationService, useValue: { success, error: vi.fn() } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(MyData);
    element = fixture.nativeElement;
    await fixture.whenStable();
  });

  afterEach(() => vi.useRealTimers());

  const button = () => element.querySelector<HTMLButtonElement>('button')!;

  async function press(): Promise<void> {
    button().click();
    await fixture.whenStable();
  }

  it('says what the file has, and what it never has', () => {
    const card = element.querySelector('section')!;

    expect(card.getAttribute('aria-labelledby')).toBe('my-data-title');
    expect(card.querySelector('h2')!.textContent!.trim()).toBe('Your data');
    expect(card.textContent).toContain('your bookings and invitations');
    expect(card.textContent).toContain("Passwords, keys and secret links aren't in it.");
    expect(button().textContent!.trim()).toBe('Download my data');
  });

  it('saves the file under today’s date and says so', async () => {
    const urls = fakeObjectUrls();
    const saved: { href: string; download: string }[] = [];
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      saved.push({ href: this.getAttribute('href')!, download: this.download });
    });
    try {
      await press();

      expect(download).toHaveBeenCalledOnce();
      expect(saved).toEqual([
        { href: 'blob:test-1', download: 'smartdesk-my-data-2026-12-14.json' },
      ]);
      expect(success).toHaveBeenCalledWith(
        'Your data was downloaded as smartdesk-my-data-2026-12-14.json.',
      );
      expect(button().disabled).toBe(false);
    } finally {
      click.mockRestore();
      urls.restore();
    }
  });

  it('can’t be pressed again while the file is on its way', async () => {
    const answer = new Subject<Blob>();
    download.mockReturnValueOnce(answer);

    await press();

    expect(button().disabled).toBe(true);
    expect(button().textContent!.trim()).toBe('Preparing your file…');
    answer.error(new ApiError(0, 'Unreachable'));
    await fixture.whenStable();
    expect(button().disabled).toBe(false);
  });

  it('says to wait a minute after a few in a row, and clears it on the next try', async () => {
    download.mockReturnValueOnce(throwError(() => new ApiError(429, 'Too many requests')));

    await press();

    expect(element.querySelector('[role="alert"]')!.textContent).toContain(
      "You've downloaded your data several times this minute. Try again in a minute.",
    );

    download.mockReturnValueOnce(throwError(() => new ApiError(500, 'Server error')));
    await press();
    expect(element.querySelector('[role="alert"]')).toBeNull();
    expect(success).not.toHaveBeenCalled();
  });
});
