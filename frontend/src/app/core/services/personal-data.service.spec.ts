import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { PersonalDataService } from './personal-data.service';

describe('PersonalDataService', () => {
  let service: PersonalDataService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PersonalDataService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('fetches the caller’s data as a file', () => {
    let file: Blob | undefined;
    service.download().subscribe((blob) => (file = blob));

    const request = http.expectOne(`${environment.apiUrl}/auth/me/data`);
    expect(request.request.method).toBe('GET');
    expect(request.request.responseType).toBe('blob');
    request.flush(new Blob(['{}'], { type: 'application/json' }));
    expect(file?.type).toBe('application/json');
  });
});
