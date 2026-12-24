import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { FIXTURE_BANNER, FormatPredictorResultsComponent, spreadSentence } from './results.component';
import { FormatPredictorResultsService } from './results.service';
import { FormatPredictorResults } from './results.model';
import { results } from './results.testing';

describe('FormatPredictorResultsComponent', () => {
  let fixture: ComponentFixture<FormatPredictorResultsComponent>;
  let service: jasmine.SpyObj<FormatPredictorResultsService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const q = (id: string) => el().querySelector(`[data-testid="${id}"]`) as HTMLElement | null;

  function render(page: FormatPredictorResults): void {
    service = jasmine.createSpyObj<FormatPredictorResultsService>('FormatPredictorResultsService', ['get']);
    service.get.and.returnValue(of(page));
    TestBed.configureTestingModule({
      imports: [FormatPredictorResultsComponent],
      providers: [{ provide: FormatPredictorResultsService, useValue: service }],
    });
    fixture = TestBed.createComponent(FormatPredictorResultsComponent);
    fixture.detectChanges();
  }

  it('should ask the server for its default level and epoch first', () => {
    render(results());
    expect(service.get).toHaveBeenCalledOnceWith({});
  });

  it('should answer the three questions in order, with the verdict first', () => {
    render(results());
    const headings = Array.from(el().querySelectorAll('h2')).map(h => h.textContent?.trim());
    expect(headings.slice(0, 3)).toEqual(['Which formats have the best odds?', 'How sure are we?', 'What would change our minds?']);
    expect(q('verdict')?.textContent).toContain('ALPHA has the best odds');
    expect(q('verdict')?.classList).toContain('Named');
  });

  it('should show the fixture banner on synthetic data only', () => {
    render(results());
    expect(q('fixture-banner')?.textContent).toContain(FIXTURE_BANNER);
    TestBed.resetTestingModule();
    render(results({ synthetic: false }));
    expect(q('fixture-banner')).toBeNull();
  });

  it('should say every figure is ours, and show the retention note and every limit', () => {
    render(results());
    expect(q('ours')?.textContent).toContain('Not a YouTube figure');
    expect(q('ours')?.textContent).toContain('36 months');
    expect(q('limits')?.querySelectorAll('li').length).toBe(3);
  });

  it('should show the all-format rate three ways, each with its denominator', () => {
    render(results());
    const b0 = q('b0')?.textContent ?? '';
    expect(b0).toContain('15%');
    expect(b0).toContain('from 100 channels');
    expect(b0).toContain('With missing results counted as failures');
  });

  it('should break the missing results down by window videos', () => {
    render(results());
    expect(q('missing')?.textContent).toContain('8 channels have missing results: 2 had 1 window video, 3 had 2 and 3 had 3 or more');
  });

  it('should show what would lose the leader its name, and never the comparison figure when one is named', () => {
    render(results());
    expect(q('lose-name')?.textContent).toContain('next 6 channels in ALPHA');
    expect(q('compare-two')).toBeNull();
  });

  it('should reload at the chosen level, keeping the period', () => {
    render(results());
    const select = q('level') as HTMLSelectElement;
    select.value = '100000';
    select.dispatchEvent(new Event('change'));
    expect(service.get).toHaveBeenCalledWith({ level: 100000, epoch: '2026-11-16' });
  });

  it('should reload for the chosen period, keeping the level', () => {
    render(results());
    const select = q('epoch') as HTMLSelectElement;
    select.value = '2026-08-27';
    select.dispatchEvent(new Event('change'));
    expect(service.get).toHaveBeenCalledWith({ level: 10000, epoch: '2026-08-27' });
  });

  it('should not offer the period before the first change unless it is the default, since it cannot be asked for', () => {
    render(results());
    const options = Array.from((q('epoch') as HTMLSelectElement).options);
    expect(options[0].disabled).toBeTrue();
    expect(options[2].textContent).toContain('default');
  });

  it("should show the server's reasons for a rejected request", () => {
    service = jasmine.createSpyObj<FormatPredictorResultsService>('FormatPredictorResultsService', ['get']);
    service.get.and.returnValue(throwError(() => new HttpErrorResponse({ status: 400, error: ['Level 5000 is not a configured level.'] })));
    TestBed.configureTestingModule({
      imports: [FormatPredictorResultsComponent],
      providers: [{ provide: FormatPredictorResultsService, useValue: service }],
    });
    fixture = TestBed.createComponent(FormatPredictorResultsComponent);
    fixture.detectChanges();
    expect(q('error')?.textContent).toContain('Level 5000 is not a configured level.');
  });

  it('should word the spread test for each of its three states', () => {
    const base = { statistic: 1, p: 0.4, runs: 500, skipped: false, detected: false, alpha: 0.1 };
    expect(spreadSentence({ ...base, skipped: true })).toContain('Not run');
    expect(spreadSentence(base)).toContain("can't yet tell the formats apart");
    expect(spreadSentence({ ...base, p: 0.03, detected: true })).toContain('differ by more than chance');
  });
});
