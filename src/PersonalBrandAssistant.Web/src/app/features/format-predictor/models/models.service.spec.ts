import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { FormatPredictorModelsService } from './models.service';
import { collecting } from './models.testing';

describe('FormatPredictorModelsService', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('should read the Models section from its own endpoint', () => {
    let stage: string | undefined;
    TestBed.inject(FormatPredictorModelsService).get().subscribe(m => (stage = m.stage));
    const req = http.expectOne('/api/format-predictor/models');
    expect(req.request.method).toBe('GET');
    req.flush(collecting());
    expect(stage).toBe('Collecting');
  });
});
