import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { LabelCheckService } from './label-check.service';

describe('LabelCheckService', () => {
  let service: LabelCheckService;
  let httpMock: HttpTestingController;
  const base = '/api/format-predictor/label-check';

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [LabelCheckService, provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(LabelCheckService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('lists past checks', () => {
    service.list().subscribe();
    expect(httpMock.expectOne(base).request.method).toBe('GET');
  });

  it('starts or resumes a check with a POST', () => {
    service.start().subscribe();
    const req = httpMock.expectOne(base);
    expect(req.request.method).toBe('POST');
  });

  it('reads a check\'s items', () => {
    service.items('s1').subscribe();
    expect(httpMock.expectOne(`${base}/s1/items`).request.method).toBe('GET');
  });

  it('saves an answer with a PUT to the item\'s position', () => {
    service.answer('s1', 3, { formatKey: 'none', storyType: 'HowTo' }).subscribe();
    const req = httpMock.expectOne(`${base}/s1/items/3`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ formatKey: 'none', storyType: 'HowTo' });
  });

  it('closes a check with a POST', () => {
    service.close('s1').subscribe();
    expect(httpMock.expectOne(`${base}/s1/close`).request.method).toBe('POST');
  });

  it('reads a check\'s result', () => {
    service.result('s1').subscribe();
    expect(httpMock.expectOne(`${base}/s1/result`).request.method).toBe('GET');
  });
});
