import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { NotificationPreferencesService } from './notification-preferences.service';

describe('NotificationPreferencesService', () => {
  const url = `${environment.apiUrl}/notification-preferences`;
  let service: NotificationPreferencesService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(NotificationPreferencesService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the caller’s own preferences', () => {
    service.get().subscribe();

    expect(http.expectOne(url).request.method).toBe('GET');
  });

  it('saves them all at once', () => {
    const request = {
      morningSummary: false,
      reminders: true,
      meetings: true,
      bookings: true,
      visitors: true,
      announcements: true,
      quietFrom: '22:00',
      quietUntil: '07:00',
    };
    service.save(request).subscribe();

    const saved = http.expectOne(url);
    expect(saved.request.method).toBe('PUT');
    expect(saved.request.body).toEqual(request);
  });
});
