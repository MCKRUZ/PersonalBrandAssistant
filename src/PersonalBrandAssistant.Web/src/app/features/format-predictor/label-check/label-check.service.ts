import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { LabelCheckAnswer, LabelCheckItems, LabelCheckResult, LabelCheckSample } from './label-check.model';

@Injectable({ providedIn: 'root' })
export class LabelCheckService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/format-predictor/label-check';

  list(): Observable<LabelCheckSample[]> {
    return this.http.get<LabelCheckSample[]>(this.baseUrl);
  }

  /** Draws a new check, or returns the open one: the server never keeps two open for a version. */
  start(): Observable<LabelCheckSample> {
    return this.http.post<LabelCheckSample>(this.baseUrl, null);
  }

  items(id: string): Observable<LabelCheckItems> {
    return this.http.get<LabelCheckItems>(`${this.baseUrl}/${id}/items`);
  }

  answer(id: string, position: number, answer: LabelCheckAnswer): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/${id}/items/${position}`, answer);
  }

  close(id: string): Observable<LabelCheckSample> {
    return this.http.post<LabelCheckSample>(`${this.baseUrl}/${id}/close`, null);
  }

  result(id: string): Observable<LabelCheckResult> {
    return this.http.get<LabelCheckResult>(`${this.baseUrl}/${id}/result`);
  }
}
