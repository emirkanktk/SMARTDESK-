import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SKIP_ERROR_NOTIFICATION } from '../interceptors/http-context.tokens';
import { Dashboard, UsualDesk } from '../models/dashboard.model';

@Injectable({ providedIn: 'root' })
export class DashboardService {
  private readonly http = inject(HttpClient);

  /**
   * Today's overview. `timeZone` (an IANA id) decides what "today" means - the server runs
   * on UTC, so without it 01:30 in Istanbul would still count as yesterday.
   */
  getDashboard(timeZone: string): Observable<Dashboard> {
    const params = new HttpParams().set('timeZone', timeZone);
    return this.http.get<Dashboard>(`${environment.apiUrl}/dashboard`, { params });
  }

  /**
   * The desk the user books most and the next days they could have it (ADR-0075); null when they
   * have none. A card of its own: when it can't be loaded it just doesn't show, with no toast.
   */
  getUsualDesk(): Observable<UsualDesk | null> {
    return this.http.get<UsualDesk | null>(`${environment.apiUrl}/dashboard/usual-desk`, {
      context: new HttpContext().set(SKIP_ERROR_NOTIFICATION, true),
    });
  }
}

/** The browser's IANA time zone, e.g. "Europe/Istanbul". */
export function browserTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}
