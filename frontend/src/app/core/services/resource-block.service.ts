import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ClosurePlan,
  ClosurePlanQuery,
  CreateResourceBlockRequest,
  ResourceBlock,
  ResourceBlockQuery,
} from '../models/resource-block.model';

@Injectable({ providedIn: 'root' })
export class ResourceBlockService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiUrl}/resource-blocks`;

  /** Blocks overlapping [from, to), earliest first, optionally for one resource. Any user. */
  getBlocks(query: ResourceBlockQuery): Observable<ResourceBlock[]> {
    let params = new HttpParams().set('from', query.from).set('to', query.to);
    if (query.resourceId) {
      params = params.set('resourceId', query.resourceId);
    }
    return this.http.get<ResourceBlock[]>(this.baseUrl, { params });
  }

  /**
   * What closing a resource for a window would do to its bookings, and where each could move
   * (ADR-0070). Admin, or the Manager of the one team the resource belongs to.
   */
  plan(query: ClosurePlanQuery): Observable<ClosurePlan> {
    const params = new HttpParams()
      .set('resourceId', query.resourceId)
      .set('startDateTime', query.startDateTime)
      .set('endDateTime', query.endDateTime);
    return this.http.get<ClosurePlan>(`${this.baseUrl}/plan`, { params });
  }

  /**
   * Admin only. 409 when another block or a Confirmed reservation overlaps the window - its
   * detail is written to be shown as-is - or when a booking can't move where it was asked to
   * any more (`block-move-unavailable`): look at the plan again.
   */
  create(request: CreateResourceBlockRequest): Observable<ResourceBlock> {
    return this.http.post<ResourceBlock>(this.baseUrl, request);
  }

  /** Admin only. The resource can be booked in that window again. */
  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }
}
