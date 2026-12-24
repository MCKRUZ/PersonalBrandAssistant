import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { FormatPredictorResultsService } from './results.service';
import { results } from './results.testing';

describe('FormatPredictorResultsService', () => {
  let service: FormatPredictorResultsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(FormatPredictorResultsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('should send no level or epoch by default, so the server picks its own', () => {
    service.get().subscribe();
    const req = http.expectOne(r => r.url === '/api/format-predictor/results');
    expect(req.request.params.keys()).toEqual([]);
    req.flush(results());
  });

  it('should send the chosen level and epoch', () => {
    service.get({ level: 1000, epoch: '2026-08-27' }).subscribe();
    const req = http.expectOne(r => r.url === '/api/format-predictor/results');
    expect(req.request.params.get('level')).toBe('1000');
    expect(req.request.params.get('epoch')).toBe('2026-08-27');
    req.flush(results());
  });

  it('should leave the epoch out when none is chosen', () => {
    service.get({ level: 10000, epoch: null }).subscribe();
    const req = http.expectOne(r => r.url === '/api/format-predictor/results');
    expect(req.request.params.has('epoch')).toBeFalse();
    req.flush(results());
  });
});
