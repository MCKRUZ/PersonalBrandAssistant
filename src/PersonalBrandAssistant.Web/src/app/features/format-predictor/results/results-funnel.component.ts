import { Component, computed, input } from '@angular/core';
import { FormatRow, Funnel, FunnelCounts } from './results.model';

interface Step { label: string; count: number; testId: string; }

/** Every channel we found, where each one went, and every enrolled channel's outcome: the denominators of every
 *  rate on the page, failed channels included. */
@Component({
  selector: 'app-results-funnel',
  standalone: true,
  template: `
    <div class="grid">
      <div>
        <h3>Found and turned away</h3>
        <table class="mini">
          <tbody>
            <tr class="total"><td>Channels found</td><td class="num" data-testid="funnel-found">{{ c().found }}</td></tr>
            @for (s of rejected(); track s.label) {
              <tr><td>{{ s.label }}</td><td class="num" [attr.data-testid]="s.testId">{{ s.count }}</td></tr>
            }
            <tr class="total"><td>Enrolled</td><td class="num" data-testid="funnel-enrolled">{{ c().enrolled }}</td></tr>
          </tbody>
        </table>
      </div>
      <div>
        <h3>What happened to the enrolled channels</h3>
        <table class="mini">
          <tbody>
            @for (s of outcomes(); track s.label) {
              <tr><td>{{ s.label }}</td><td class="num" [attr.data-testid]="s.testId">{{ s.count }}</td></tr>
            }
          </tbody>
        </table>
        <p class="note">Of the channels with a result due, {{ c().quitters }} posted fewer than 3 videos.
          {{ c().uploadsAtEnrolmentUnknown }} had no upload count recorded at enrolment.</p>
      </div>
      <div>
        <h3>By format</h3>
        <table class="mini">
          <thead><tr><th>Format</th><th class="num">Found</th><th class="num">Enrolled</th><th class="num">Format full</th><th class="num">Missing</th></tr></thead>
          <tbody>
            @for (f of byFormat(); track f.key) {
              <tr><td>{{ f.name }}</td><td class="num">{{ f.counts.found }}</td><td class="num">{{ f.counts.enrolled }}</td>
                <td class="num">{{ f.counts.formatFull }}</td><td class="num">{{ f.counts.outcomes.missing }}</td></tr>
            }
          </tbody>
        </table>
        @if (unseenFormats() > 0) {
          <p class="note" data-testid="funnel-unseen">{{ unseenFormats() === 1 ? '1 format' : unseenFormats() + ' formats' }}
            found no channel and {{ unseenFormats() === 1 ? 'is' : 'are' }} not listed.</p>
        }
      </div>
    </div>
  `,
  styles: [`
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 20px; }
    h3 { font-size: 12px; font-weight: 500; text-transform: uppercase; color: var(--text-secondary); margin: 0 0 8px; }
    .mini { width: 100%; border-collapse: collapse; font-size: 13px; }
    .mini th { text-align: left; font-weight: 500; color: var(--text-secondary); font-size: 11px; padding: 4px 6px; border-bottom: 1px solid var(--surface-border); }
    .mini td { padding: 5px 6px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 45%, transparent); color: var(--text-primary); }
    .mini tr.total td { font-weight: 600; }
    .num { font-family: var(--font-mono); text-align: right; }
    th.num { text-align: right; }
    .note { color: var(--text-secondary); font-size: 12px; margin: 8px 0 0; }
  `],
})
export class ResultsFunnelComponent {
  readonly funnel = input.required<Funnel>();
  readonly formats = input.required<FormatRow[]>();

  readonly c = computed<FunnelCounts>(() => this.funnel().overall);

  readonly rejected = computed<Step[]>(() => {
    const c = this.c();
    return [
      { label: 'Subscribers hidden', count: c.subscribersHidden, testId: 'funnel-hidden' },
      { label: 'Over the subscriber cap', count: c.overSubscriberCap, testId: 'funnel-over-cap' },
      { label: 'Age could not be told', count: c.ageUndeterminable, testId: 'funnel-age-unknown' },
      { label: 'Too old', count: c.tooOld, testId: 'funnel-too-old' },
      { label: 'Format already full', count: c.formatFull, testId: 'funnel-format-full' },
      { label: 'Could not be evaluated', count: c.evaluationFailed, testId: 'funnel-eval-failed' },
      { label: 'Rejected, reason not recorded', count: c.unclassified, testId: 'funnel-unclassified' },
      { label: 'Vanished before evaluation', count: c.vanishedBeforeEvaluation, testId: 'funnel-vanished' },
      { label: 'Waiting for evaluation', count: c.waitingForEvaluation, testId: 'funnel-waiting' },
    ];
  });

  readonly outcomes = computed<Step[]>(() => {
    const o = this.c().outcomes;
    return [
      { label: 'Success', count: o.success, testId: 'outcome-success' },
      { label: 'Failure', count: o.failure, testId: 'outcome-failure' },
      { label: 'Missing results', count: o.missing, testId: 'outcome-missing' },
      { label: 'Poorly watched (too few checks)', count: o.poorlyWatched, testId: 'outcome-poorly-watched' },
      { label: 'Crossed a view-count change', count: o.crossedViewCountChange, testId: 'outcome-crossed' },
      { label: 'Overdue', count: o.overdue, testId: 'outcome-overdue' },
      { label: 'Still running', count: o.stillRunning, testId: 'outcome-still-running' },
    ];
  });

  /** Only formats that found a channel: a row of zeros says nothing, and 45 of them would bury the rest. */
  readonly byFormat = computed(() => {
    const names = new Map(this.formats().map(f => [f.formatId, f.name]));
    return this.funnel().byFormat.filter(f => f.counts.found > 0).map(f => ({ ...f, name: names.get(f.formatId) ?? f.key }));
  });
  readonly unseenFormats = computed(() => this.funnel().byFormat.length - this.byFormat().length);
}
