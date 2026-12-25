import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { FormatPredictorModels } from './models.model';

@Injectable({ providedIn: 'root' })
export class FormatPredictorModelsService {
  private readonly http = inject(HttpClient);

  get(): Observable<FormatPredictorModels> {
    return this.http.get<FormatPredictorModels>('/api/format-predictor/models');
  }
}
