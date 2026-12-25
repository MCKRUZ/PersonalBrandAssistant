import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { MODELS_FIXTURE_BANNER, NOT_YET_ANSWERED, ResultsModelsComponent } from './models-section.component';
import { FormatPredictorModelsService } from './models.service';
import { FormatPredictorModels } from './models.model';
import {
  blocked, collecting, frozen, frozenOpen, gate, notApproved, notEnough, owner, scoredB1, scoredShips,
} from './models.testing';

describe('ResultsModelsComponent', () => {
  let fixture: ComponentFixture<ResultsModelsComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const q = (id: string) => el().querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
  const text = (id: string) => q(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  /** A table's cells, each trimmed, joined by one space: textContent alone runs adjacent cells together. */
  const cells = (root: Element | null) => Array.from(root?.querySelectorAll('th, td') ?? [])
    .map(c => (c.textContent ?? '').replace(/\s+/g, ' ').trim()).join(' ');
  const drawer = (id: string) => q(`drawer-${id}`) as HTMLDetailsElement | null;
  const drawers = () => Array.from(el().querySelectorAll('details')).map(d => d.getAttribute('data-testid'));

  function render(models: FormatPredictorModels | 'error'): void {
    const service = jasmine.createSpyObj<FormatPredictorModelsService>('FormatPredictorModelsService', ['get']);
    service.get.and.returnValue(models === 'error'
      ? throwError(() => new HttpErrorResponse({ status: 500 }))
      : of(models));
    TestBed.configureTestingModule({
      imports: [ResultsModelsComponent],
      providers: [{ provide: FormatPredictorModelsService, useValue: service }],
    });
    fixture = TestBed.createComponent(ResultsModelsComponent);
    fixture.detectChanges();
  }

  function open(id: string): void {
    drawer(id)!.open = true;
    fixture.detectChanges();
  }

  describe('before the freeze', () => {
    it('should say no model answers yet, that B1 is in use, and why we are waiting', () => {
      render(collecting());
      expect(text('models-verdict')).toBe(NOT_YET_ANSWERED);
      // Before live data the format table can be empty, so the sentence must not call it the answer outright.
      expect(NOT_YET_ANSWERED).not.toContain('what to go by');
      expect(NOT_YET_ANSWERED).toContain('which says whether it has enough results yet');
      expect(text('in-use')).toBe('In use: B1');
      expect(text('models-headline')).toBe('Waiting for 188 more finished training channels (412 of 600).');
      expect(drawers()).toEqual(['drawer-gates', 'drawer-formats', 'drawer-left-out']);
      expect(drawer('gates')!.open).toBeFalse();
    });

    it('should show each gate with what it has and what it needs', () => {
      render(collecting());
      expect(text('gate-training')).toContain('412 needs 600');
      expect(text('gate-successes')).toContain('Successes at 10,000 views');
      expect(text('gate-successes')).toContain('31 needs 20');
      expect(text('levels-fit')).toContain('10,000 views: 31 successes so far, enough to fit');
      expect(text('levels-fit')).toContain('100,000 views: 3 successes so far, 20 needed to fit');
    });

    it('should open the gates when blocked, and never round a share under the bar up to it', () => {
      render(blocked());
      expect(drawer('gates')!.open).toBeTrue();
      expect(q('models-verdict')!.classList).toContain('blocked');
      expect(text('gate-labels')).toContain('79.6% needs 80%');
      expect(text('gate-labels')).toContain('796 of 1000');
    });

    it('should say synthetic data is exempt from the label gate', () => {
      render(collecting({ gate: gate({ labelGateApplies: false }) }));
      expect(text('gate-labels')).toContain('Exempt');
    });

    it('should list training counts only, with no test column yet', () => {
      render(collecting());
      open('formats');
      expect(el().querySelectorAll('[data-testid="format-counts"] th').length).toBe(2);
      expect(text('drawer-formats')).toContain('training so far');
    });

    it('should show only the reason and the left-out features while live data is not approved', () => {
      render(notApproved());
      expect(text('models-headline')).toBe('Live data needs derived-metrics approval, so nothing is modelled yet.');
      expect(drawers()).toEqual(['drawer-left-out']);
      expect(q('models-fixture-banner')).toBeNull();
    });
  });

  describe('frozen', () => {
    it('should open the freeze drawer and give the one scoring date', () => {
      render(frozen());
      expect(drawer('freeze')!.open).toBeTrue();
      expect(text('drawer-freeze')).toContain('Frozen 2027-06-01, scoring 2028-01-26');
      expect(text('freeze-enrolment')).toContain('Every format filled its 50 slots, training channels included.');
      expect(text('freeze-enrolment')).not.toContain('test slots');
      expect(text('freeze-scoring')).toContain('85 days after enrolment closes');
      expect(text('freeze-scoring')).not.toContain('At the latest');
      expect(text('freeze-frozen')).toContain('synthetic data, so every label was used.');
      expect(q('drawer-figures')).toBeNull();
    });

    it('should call the scoring date a latest date while enrolment is still open', () => {
      render(frozenOpen());
      expect(text('drawer-freeze')).toContain('scoring 2028-03-01 at the latest');
      expect(text('freeze-enrolment')).toContain('Open');
      expect(text('freeze-enrolment')).toContain('or on 2027-12-07 at the latest');
      expect(text('freeze-enrolment')).toContain('Closes when every format has 50 enrolled channels, training ones included');
      expect(text('freeze-scoring')).toContain('At the latest. 85 days after enrolment closes');
      expect(text('freeze-finished')).toContain('300 of 900 so far');
    });

    it('should name the accepted labeller versions on real data', () => {
      render(frozen({ synthetic: false }));
      expect(text('freeze-frozen')).toContain('labels from labeller versions v2, v3.');
    });

    it('should mark the level too thin to fit', () => {
      render(frozen());
      expect(text('levels-fit')).toContain('10,000 views: fitted on 41 successes');
      expect(text('levels-fit')).toContain('100,000 views: Too few successes to fit.');
    });
  });

  describe('scored', () => {
    it('should answer the owner with Model A when it ships, highest chance first', () => {
      render(scoredShips());
      expect(q('models-verdict')!.classList).toContain('ships');
      expect(text('in-use')).toBe('In use: Model A');
      const rows = Array.from(el().querySelectorAll('[data-testid="owner"] tbody tr')).map(r => r.querySelector('td')?.textContent);
      expect(rows).toEqual(['Alpha explainers', 'Beta stories']);
      const alphaLong = el().querySelector('[data-testid="owner"] tbody tr td:nth-child(2)')!;
      expect(alphaLong.querySelector('strong')!.textContent).toBe('14.2%');
      expect(alphaLong.querySelector('.range')!.textContent).toBe('12.2% to 17.2%');
      expect(text('owner-note')).toBe(owner().note);
    });

    it('should flag an owner table built on too few similar channels', () => {
      render(scoredShips({ owner: owner({ extrapolation: true, note: 'Only 12 training channels started like this.' }) }));
      expect(q('owner-note')!.classList).toContain('neg');
    });

    it('should keep B1 and show no owner table when Model A did not ship', () => {
      render(scoredB1());
      expect(q('models-verdict')!.classList).toContain('stays');
      expect(text('models-verdict')).toContain('Model A did not beat B1. We use B1.');
      expect(q('owner')).toBeNull();
      expect(text('in-use')).toBe('In use: B1');
    });

    it('should preview the gains that decide Model A and the scored count', () => {
      render(scoredShips());
      expect(text('drawer-figures')).toContain('A vs B1 +0.0041, A vs A0 +0.0022');
      expect(text('drawer-scored')).toContain('900 of 1,350 test channels');
      expect(text('drawer-model-b')).toContain('Model B did not beat the models before it.');
      expect(drawers()).toEqual(['drawer-freeze', 'drawer-figures', 'drawer-model-b', 'drawer-splits', 'drawer-scored',
        'drawer-formats', 'drawer-left-out']);
      expect(drawer('freeze')!.open).toBeFalse();
    });

    it('should read the gains at the ship level with the range the freeze fixed', () => {
      render(scoredShips());
      open('figures');
      expect(el().querySelector('[data-testid="level-10000"]')!.getAttribute('aria-pressed')).toBe('true');
      expect(text('gains')).toContain('99% range');
      expect(cells(q('gains'))).toContain('Model A vs B1 +0.0041 +0.0012 to +0.0071  Model A better decides Model A');
      expect(cells(q('gains'))).toContain("A0 vs B1 +0.0019 -0.0004 to +0.0042  can't tell apart reported only");
      expect(cells(q('gains'))).toContain('Model B vs Model A +0.0090 +0.0050 to +0.0130  Model B better decides Model B');
      expect(cells(q('gains'))).toContain('Model B vs B1 +0.0131 +0.0080 to +0.0180  Model B better reported only');
      expect(q('reported-only')).toBeNull();
    });

    it('should mark the other levels as reported only, never used to ship', () => {
      render(scoredShips());
      open('figures');
      (el().querySelector('[data-testid="level-1000"]') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(text('reported-only')).toContain('never used to ship');
      expect(text('gains')).not.toContain('decides');
    });

    it('should show calibration groups for every model', () => {
      render(scoredShips());
      open('figures');
      expect(el().querySelectorAll('[data-testid="bins"] table').length).toBe(4);
    });

    it('should show every split for every level, with the worst case and its own channel count', () => {
      render(scoredShips());
      open('splits');
      expect(cells(q('splits-10000'))).toContain('Worst case: missing results count as failures 1,010');
      expect(cells(q('splits-10000'))).toContain('Early video length unknown or evenly split 0 none none none none none');
      expect(q('splits-1000')).not.toBeNull();
      expect(q('splits-100000')).not.toBeNull();
    });

    it('should say who was scored and why the rest were left out', () => {
      render(scoredShips());
      open('scored');
      expect(text('scored-counts')).toContain('1,350 test channels, 900 scored (400 needed for a verdict).');
      expect(text('scored-counts')).toContain('30 crossed a view-count change');
    });

    it('should say Model B is asked about a month in, from whether its early videos reached each level by day 7', () => {
      render(scoredShips());
      expect(text('drawer-model-b')).toContain('about a month after a channel starts (day 30)');
      expect(text('drawer-model-b')).not.toContain('a week after');
    });

    it('should show the actual scoring date and the due date the rule fixed when the run was late', () => {
      const m = scoredShips();
      render({ ...m, verdict: { ...m.verdict!, scoredAt: '2028-01-27T04:00:00+00:00' } });
      open('freeze');
      expect(text('freeze-scoring')).toContain('2028-01-27');
      expect(text('freeze-scoring')).toContain('Due 2028-01-26, 85 days after enrolment closed');
    });

    it('should say no gain decided anything when fewer than the minimum were scored', () => {
      const m = scoredShips();
      const f = m.verdict!.figures;
      render({ ...m, inUse: 'B1', verdict: { ...m.verdict!, modelA: 'NotEnoughData', modelB: 'NotEnoughData',
        figures: { ...f, modelBFailed: null, counts: { ...f.counts, scored: 300 } } } });
      open('figures');
      expect(cells(q('gains'))).toContain('Model A vs B1 +0.0041 +0.0012 to +0.0071  Model A better not used: too few scored');
      expect(text('gains')).not.toContain('decides');
    });

    it('should say so when no channel was scored, instead of empty tables', () => {
      render(notEnough());
      expect(text('drawer-figures')).toContain('nothing scored');
      open('figures');
      expect(text('none-scored')).toBe('No test channel was scored at 10,000 views.');
      expect(q('gains')).toBeNull();
      expect(text('models-verdict')).toContain('Not enough data: 0 scored channels, 400 needed.');
    });
  });

  it('should show the fixture banner on synthetic data only', () => {
    render(collecting());
    expect(text('models-fixture-banner')).toBe(MODELS_FIXTURE_BANNER);
  });

  it('should show its own error and nothing else when the section fails to load', () => {
    render('error');
    expect(text('models-error')).toBe('The Models section could not be loaded.');
    expect(q('models-lead')).toBeNull();
  });
});
