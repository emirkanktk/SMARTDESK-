import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  NotificationPreferences,
  SaveNotificationPreferencesRequest,
} from '../models/notification-preferences.model';

/** The signed-in user's own notification preferences (ADR-0072). */
@Injectable({ providedIn: 'root' })
export class NotificationPreferencesService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/notification-preferences`;

  /** Every kind, at any hour, until they're saved. */
  get(): Observable<NotificationPreferences> {
    return this.http.get<NotificationPreferences>(this.url);
  }

  /** All of them at once; 400 for quiet hours with one end, off the quarter hour, or empty. */
  save(request: SaveNotificationPreferencesRequest): Observable<NotificationPreferences> {
    return this.http.put<NotificationPreferences>(this.url, request);
  }
}
