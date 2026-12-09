import { HttpClient, HttpContext, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ANONYMOUS_REQUEST, SKIP_ERROR_NOTIFICATION } from '../interceptors/http-context.tokens';
import {
  NewVisit,
  VISIT_TOKEN_HEADER,
  Visit,
  VisitInvitation,
  VisitRequest,
} from '../models/visit.model';

/** Something that happens on a visit's day. */
export type VisitStep = 'arrived' | 'left';

/**
 * Visitors (ADR-0069): everyone's own, a day's for reception (Admins), and a visitor's
 * invitation, asked with its link's token and nobody signed in.
 */
@Injectable({ providedIn: 'root' })
export class VisitService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/visits`;

  mine(): Observable<Visit[]> {
    return this.http.get<Visit[]>(`${this.url}/mine`);
  }

  /** Everyone's visitors on a day (today when null) in the browser's time zone: Admins only. */
  onDay(date: string | null, timeZone: string): Observable<Visit[]> {
    let params = new HttpParams().set('timeZone', timeZone);
    if (date) params = params.set('date', date);
    return this.http.get<Visit[]>(this.url, { params });
  }

  /** The page shows what went wrong with the form itself. */
  create(request: VisitRequest): Observable<NewVisit> {
    return this.http.post<NewVisit>(this.url, request, {
      context: new HttpContext().set(SKIP_ERROR_NOTIFICATION, true),
    });
  }

  /** A new link for the visitor; the old one stops working. */
  newLink(id: string): Observable<NewVisit> {
    return this.http.post<NewVisit>(`${this.url}/${encodeURIComponent(id)}/link`, null);
  }

  /** Their host, or reception, says they've arrived or left. */
  record(id: string, step: VisitStep): Observable<Visit> {
    return this.http.post<Visit>(`${this.url}/${encodeURIComponent(id)}/${step}`, null);
  }

  cancel(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${encodeURIComponent(id)}`);
  }

  /** 404 when the link isn't the visit's (any more); the page says so itself. */
  invitation(id: string, token: string): Observable<VisitInvitation> {
    return this.http.get<VisitInvitation>(`${this.url}/${encodeURIComponent(id)}/invitation`, {
      headers: new HttpHeaders({ [VISIT_TOKEN_HEADER]: token }),
      context: new HttpContext().set(ANONYMOUS_REQUEST, true).set(SKIP_ERROR_NOTIFICATION, true),
    });
  }

  /** The visitor says they've arrived, or are leaving; the page shows what went wrong. */
  invitationStep(id: string, token: string, step: VisitStep): Observable<VisitInvitation> {
    return this.http.post<VisitInvitation>(
      `${this.url}/${encodeURIComponent(id)}/invitation/${step}`,
      null,
      {
        headers: new HttpHeaders({ [VISIT_TOKEN_HEADER]: token }),
        context: new HttpContext().set(ANONYMOUS_REQUEST, true).set(SKIP_ERROR_NOTIFICATION, true),
      },
    );
  }
}
