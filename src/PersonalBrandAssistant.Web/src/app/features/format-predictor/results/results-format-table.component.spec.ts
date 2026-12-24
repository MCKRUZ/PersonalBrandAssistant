import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ResultsFormatTableComponent } from './results-format-table.component';
import { FormatRow } from './results.model';
import { format, ways } from './results.testing';
import { barScale, barSpan, pct } from './results-format';

describe('ResultsFormatTableComponent', () => {
  let fixture: ComponentFixture<ResultsFormatTableComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const row = (key: string) => el().querySelector(`[data-testid="row-${key}"]`) as HTMLElement;

  function render(formats: FormatRow[], best: string | null = null): void {
    TestBed.configureTestingModule({ imports: [ResultsFormatTableComponent] });
    fixture = TestBed.createComponent(ResultsFormatTableComponent);
    fixture.componentRef.setInput('formats', formats);
    fixture.componentRef.setInput('b0', ways({ estimate: 0.15, low: 0.11, high: 0.2 }));
    fixture.componentRef.setInput('bestFormatId', best);
    fixture.detectChanges();
  }

  it('should keep the server order and tag only the named format', () => {
    render([format('alpha'), format('beta')], 'id-beta');
    const keys = Array.from(el().querySelectorAll('tbody tr')).map(r => r.getAttribute('data-testid'));
    expect(keys).toEqual(['row-alpha', 'row-beta']);
    expect(row('beta').textContent).toContain('best odds');
    expect(row('alpha').textContent).not.toContain('best odds');
  });

  it('should tag nothing when no format is named', () => {
    render([format('alpha'), format('beta')]);
    expect(el().textContent).not.toContain('best odds');
  });

  it('should show channels, failures and quitters with the quitters who succeeded', () => {
    render([format('alpha')]);
    expect(row('alpha').textContent).toContain('44 failed, 5 quit (1 of them succeeded)');
  });

  it('should show AI feasibility and work per video in their own columns, marking proposed ratings', () => {
    render([format('alpha', { aiFeasibility: 2, workPerVideo: 5, ratingStatus: 'Proposed' })]);
    const cells = Array.from(row('alpha').querySelectorAll('td')).map(c => c.textContent?.trim() ?? '');
    expect(cells).toContain('2 proposed');
    expect(cells).toContain('5');
    expect(cells[1]).toContain('12%');
  });

  it('should say a format with no results has none, rather than draw an empty range', () => {
    render([format('empty', { rates: ways({ n: 0, successes: 0, failures: 0 }) })]);
    expect(row('empty').textContent).toContain('No channel in this format has a result yet.');
    expect(row('empty').querySelector('.axis')).toBeNull();
  });

  it('should mark a format left out of the pooled fit', () => {
    render([format('alone', { rates: ways({ pooled: false }) })]);
    expect(row('alone').textContent).toContain('not pooled');
  });
});

describe('results formatting', () => {
  it('should keep one decimal under 1% so a small rate never reads as 0%', () => {
    expect(pct(0.004)).toBe('0.4%');
    expect(pct(0)).toBe('0%');
    expect(pct(0.126)).toBe('13%');
  });

  it('should round the bar axis up to the next 10 points, at least 10 and at most 100', () => {
    expect(barScale([0.02])).toBe(0.1);
    expect(barScale([0.31, 0.12])).toBeCloseTo(0.4);
    expect(barScale([0.97])).toBe(1);
  });

  it('should place a range on the axis as percentages', () => {
    expect(barSpan(0.1, 0.2, 0.4)).toEqual({ left: '25%', width: '25%' });
  });
});
