import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** The signed-in user's own data (ADR-0073). */
@Injectable({ providedIn: 'root' })
export class PersonalDataService {
  private readonly http = inject(HttpClient);

  /** Everything SmartDesk keeps about the caller, as the JSON file to save. */
  download(): Observable<Blob> {
    return this.http.get(`${environment.apiUrl}/auth/me/data`, { responseType: 'blob' });
  }
}
