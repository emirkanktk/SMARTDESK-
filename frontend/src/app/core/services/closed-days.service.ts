import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AddPublicHolidaysRequest,
  ClosedDay,
  ClosedDayPlan,
  CreateClosedDayRequest,
  PublicHoliday,
} from '../models/closed-day.model';

/**
 * The days the office is closed (ADR-0071): anyone reads them, an Admin closes days or opens them
 * again.
 */
@Injectable({ providedIn: 'root' })
export class ClosedDaysService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiUrl}/closed-days`;

  /** Closed days from `from` (the office's today when left out) to `to`, earliest first. */
  list(from?: string, to?: string): Observable<ClosedDay[]> {
    let params = new HttpParams();
    if (from) params = params.set('from', from);
    if (to) params = params.set('to', to);
    return this.http.get<ClosedDay[]>(this.baseUrl, { params });
  }

  /** Admin only. What closing `date` - all day, or from `closesAt` on - would do to its bookings. */
  plan(date: string, closesAt?: string | null): Observable<ClosedDayPlan> {
    let params = new HttpParams().set('date', date);
    if (closesAt) params = params.set('closesAt', closesAt);
    return this.http.get<ClosedDayPlan>(`${this.baseUrl}/plan`, { params });
  }

  /**
   * Admin only. 409 `closed-day-has-bookings` when bookings run into it and they weren't let go
   * with it, `closed-day-exists` when it's closed already.
   */
  create(request: CreateClosedDayRequest): Observable<ClosedDay> {
    return this.http.post<ClosedDay>(this.baseUrl, request);
  }

  /** Admin only. The day can be booked again; bookings it took stay as they are. */
  remove(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }

  /** Admin only. Turkey's public holidays in `year`; 400 for a year they aren't known for yet. */
  holidays(year: number): Observable<PublicHoliday[]> {
    return this.http.get<PublicHoliday[]>(`${this.baseUrl}/holidays/${year}`);
  }

  /** Admin only. Closes the office on the year's holidays to come that it isn't closed on yet. */
  addHolidays(request: AddPublicHolidaysRequest): Observable<ClosedDay[]> {
    return this.http.post<ClosedDay[]>(`${this.baseUrl}/holidays`, request);
  }
}
