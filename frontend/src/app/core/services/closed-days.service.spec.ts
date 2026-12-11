import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ClosedDaysService } from './closed-days.service';

describe('ClosedDaysService', () => {
  const base = `${environment.apiUrl}/closed-days`;
  let service: ClosedDaysService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ClosedDaysService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists closed days, from and to only when given', () => {
    service.list().subscribe();
    service.list('2026-12-01', '2026-12-31').subscribe();

    expect(http.expectOne(base).request.params.keys()).toEqual([]);
    const ranged = http.expectOne((r) => r.url === base && r.params.has('from'));
    expect(ranged.request.params.get('from')).toBe('2026-12-01');
    expect(ranged.request.params.get('to')).toBe('2026-12-31');
  });

  it('plans a day, from its closing time when it closes early', () => {
    service.plan('2026-10-28', '13:00').subscribe();
    service.plan('2026-10-29').subscribe();

    const [early, whole] = http.match((r) => r.url === `${base}/plan`);
    expect(early.request.params.get('date')).toBe('2026-10-28');
    expect(early.request.params.get('closesAt')).toBe('13:00');
    expect(whole.request.params.has('closesAt')).toBe(false);
  });

  it('closes a day, opens it again by its id, and adds the holidays of a year', () => {
    const request = { date: '2026-10-29', name: 'Republic Day', cancelReservations: true };
    service.create(request).subscribe();
    service.remove('day/1').subscribe();
    service.holidays(2027).subscribe();
    service.addHolidays({ year: 2027 }).subscribe();

    expect(http.expectOne({ method: 'POST', url: base }).request.body).toEqual(request);
    http.expectOne({ method: 'DELETE', url: `${base}/day%2F1` });
    http.expectOne({ method: 'GET', url: `${base}/holidays/2027` });
    expect(http.expectOne({ method: 'POST', url: `${base}/holidays` }).request.body).toEqual({
      year: 2027,
    });
  });
});
