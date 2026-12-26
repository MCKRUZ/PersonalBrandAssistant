import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { FormatPredictorResults, ResultsQuery } from './results.model';

@Injectable({ providedIn: 'root' })
export class FormatPredictorResultsService {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/format-predictor/results';

  /** Without a level or epoch the server picks the headline level and the default epoch. */
  get(query: ResultsQuery = {}): Observable<FormatPredictorResults> {
    let params = new HttpParams();
    if (query.level != null) {
      params = params.set('level', query.level);
    }
    if (query.epoch) {
      params = params.set('epoch', query.epoch);
    }
    return this.http.get<FormatPredictorResults>(this.url, { params });
  }
}
