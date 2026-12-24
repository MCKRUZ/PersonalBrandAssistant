import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ResultsFunnelComponent } from './results-funnel.component';
import { ResultsLabelledComponent } from './results-labelled.component';
import { counts, format, rate } from './results.testing';

describe('ResultsFunnelComponent', () => {
  let fixture: ComponentFixture<ResultsFunnelComponent>;
  const q = (id: string) => (fixture.nativeElement as HTMLElement).querySelector(`[data-testid="${id}"]`)?.textContent?.trim();

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [ResultsFunnelComponent] });
    fixture = TestBed.createComponent(ResultsFunnelComponent);
    const alpha = format('alpha');
    fixture.componentRef.setInput('funnel', { overall: counts(), byFormat: [{ formatId: alpha.formatId, key: 'alpha', counts: counts() }] });
    fixture.componentRef.setInput('formats', [alpha]);
    fixture.detectChanges();
  });

  it('should show every found channel and where it went', () => {
    expect(q('funnel-found')).toBe('120');
    expect(q('funnel-format-full')).toBe('7');
    expect(q('funnel-enrolled')).toBe('100');
  });

  it('should show every outcome, the ones left out of the rate included', () => {
    expect(q('outcome-missing')).toBe('8');
    expect(q('outcome-overdue')).toBe('2');
    expect(q('outcome-still-running')).toBe('7');
  });

  it('should name formats in the by-format table', () => {
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('ALPHA');
  });

  it('should leave out formats that found no channel, and say how many', () => {
    const alpha = format('alpha');
    const empty = format('empty');
    const none = counts({ found: 0, enrolled: 0, formatFull: 0 });
    fixture.componentRef.setInput('funnel', {
      overall: counts(),
      byFormat: [{ formatId: alpha.formatId, key: 'alpha', counts: counts() }, { formatId: empty.formatId, key: 'empty', counts: none }],
    });
    fixture.componentRef.setInput('formats', [alpha, empty]);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('EMPTY');
    expect(q('funnel-unseen')).toContain('1 format found no channel and is not listed.');
  });
});

describe('ResultsLabelledComponent', () => {
  let fixture: ComponentFixture<ResultsLabelledComponent>;
  const q = (id: string) => (fixture.nativeElement as HTMLElement).querySelector(`[data-testid="${id}"]`);

  function render(shown: boolean): void {
    TestBed.configureTestingModule({ imports: [ResultsLabelledComponent] });
    fixture = TestBed.createComponent(ResultsLabelledComponent);
    fixture.componentRef.setInput('view', {
      shown, withheldReason: shown ? null : "The hand-check hasn't passed, so its labels aren't used.", labellerVersion: 'v1',
      gate: shown ? 'Passed' : 'Failed', caveat: 'Only channels with at least 3 labelled videos.',
      agreement: [{ formatId: 'id-alpha', key: 'alpha', same: 9, other: 1, mixed: 0, none: 0, tooFewLabels: 2, agreement: 0.9 },
        { formatId: 'id-empty', key: 'empty', same: 0, other: 0, mixed: 0, none: 0, tooFewLabels: 0, agreement: null }],
      rows: [{ formatId: 'id-alpha', key: 'alpha', name: 'ALPHA', headline: rate() },
        { formatId: 'id-empty', key: 'empty', name: 'EMPTY', headline: rate({ n: 0 }) }],
    });
    fixture.detectChanges();
  }

  it('should show only the reason when the labelled view is withheld', () => {
    render(false);
    expect(q('labelled-withheld')?.textContent).toContain("hasn't passed");
    expect(q('labelled-agreement')).toBeNull();
  });

  it('should show agreement and labelled rates when shown', () => {
    render(true);
    expect(q('labelled-agreement')?.textContent).toContain('90%');
    expect(q('labelled-rates')?.textContent).toContain('ALPHA');
  });

  it('should leave out formats with no labelled channel, and say how many', () => {
    render(true);
    expect(q('labelled-agreement')?.textContent).not.toContain('empty');
    expect(q('labelled-rates')?.textContent).not.toContain('EMPTY');
    const note = q('labelled-unseen')?.textContent ?? '';
    expect(note).toContain('1 search format with no labelled channel');
    expect(note).toContain('1 labelled format with no result yet');
  });
});
