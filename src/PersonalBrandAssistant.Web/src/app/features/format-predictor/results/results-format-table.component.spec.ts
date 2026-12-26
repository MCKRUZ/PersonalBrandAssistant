import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ResultsFormatTableComponent } from './results-format-table.component';
import { FormatRow } from './results.model';
import { format, rate, ways } from './results.testing';
import { barScale, barSpan, leftOut, pct, rateLine } from './results-format';

describe('ResultsFormatTableComponent', () => {
  let fixture: ComponentFixture<ResultsFormatTableComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const row = (key: string) => el().querySelector(`[data-testid="row-${key}"]`) as HTMLElement;
  const none = { n: 0, successes: 0, failures: 0 };
  const empty = (key: string) =>
    format(key, { chanceBest: null, rates: { headline: rate(none), optimistic: rate(none), worstCase: rate(none) } });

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
    render([empty('empty')]);
    expect(row('empty').textContent).toContain('No channel in this format has a result yet.');
    expect(row('empty').querySelector('.axis')).toBeNull();
  });

  it('should not give the all-format band a range when no channel is behind it', () => {
    TestBed.configureTestingModule({ imports: [ResultsFormatTableComponent] });
    fixture = TestBed.createComponent(ResultsFormatTableComponent);
    fixture.componentRef.setInput('formats', [format('alpha')]);
    fixture.componentRef.setInput('b0', ways({ n: 0, low: 0.002, high: 0.998 }));
    fixture.detectChanges();
    expect(el().querySelector('thead')?.textContent).toContain('all formats no result yet');
  });

  it('should fold empty formats behind one button when some format has results, and show them on request', () => {
    render([format('alpha'), empty('e1'), empty('e2')]);
    expect(row('e1')).toBeNull();
    const button = el().querySelector('[data-testid="show-empty"]') as HTMLButtonElement;
    expect(button.textContent).toContain('Show the 2 formats with no result yet');

    button.click();
    fixture.detectChanges();
    expect(row('e2').textContent).toContain('No channel in this format has a result yet.');
    expect(el().querySelector('[data-testid="show-empty"]')).toBeNull();
  });

  it('should show range, channels, failures and what is left out beside the other two ways too', () => {
    const exclusions = [{ reason: 'Missing results', count: 4 }, { reason: 'Overdue', count: 0 }];
    const quitters = [{ reason: 'Quitters', count: 5 }];
    render([format('alpha', { rates: { ...ways({ exclusions }), optimistic: rate({ n: 45, exclusions: quitters }),
      worstCase: rate({ n: 56, failures: 50 }) } })]);
    const text = row('alpha').textContent ?? '';
    expect(text).toContain('8% to 17%, n 45, 44 failed');
    expect(text).toContain('Left out: 5 quitters.');
    expect(text).toContain('8% to 17%, n 56, 50 failed');
    expect(text).toContain('Left out: 4 missing results.');
    expect(text).not.toContain('overdue');
  });

  it('should say no result yet for a way with no channels', () => {
    render([format('alpha', { rates: { ...ways(), optimistic: rate({ n: 0 }) } })]);
    expect(row('alpha').textContent).toContain('no result yet');
  });

  it('should show a format whose only channels are missing results, with its worst case', () => {
    const missing = [{ reason: 'Missing results', count: 10 }];
    render([format('alpha'), format('gone', { chanceBest: null,
      rates: { headline: rate({ ...none, exclusions: missing }), optimistic: rate(none), worstCase: rate({ n: 10, failures: 10 }) } })]);
    expect(el().querySelector('[data-testid="show-empty"]')).toBeNull();
    const text = row('gone').textContent ?? '';
    expect(text).toContain('Left out: 10 missing results.');
    expect(text).toContain('n 10, 10 failed');
  });

  it('should leave chance best blank when it was not computed, rather than show a number', () => {
    render([format('alpha', { chanceBest: null })]);
    const cells = Array.from(row('alpha').querySelectorAll('td')).map(c => c.textContent?.trim() ?? '');
    expect(cells[6]).toBe('n/a');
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

  it('should give a rate with its range, channels and failures, and no figure at all from no channels', () => {
    expect(rateLine(rate())).toBe('12% (8% to 17%) from 50 channels, 44 failed');
    expect(rateLine(rate({ n: 0 }))).toBe('no result yet (0 channels)');
    expect(leftOut(rate())).toBe('Nothing left out.');
  });

  it('should place a range on the axis as percentages', () => {
    expect(barSpan(0.1, 0.2, 0.4)).toEqual({ left: '25%', width: '25%' });
  });
});
