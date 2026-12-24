import { Component, computed, input } from '@angular/core';
import { LabelledView } from './results.model';
import { pct, range } from './results-format';

/** The secondary view: channels grouped by the format our labeller saw in their videos, not the search that found
 *  them. Withheld on real data until the owner's hand-check has passed. */
@Component({
  selector: 'app-results-labelled',
  standalone: true,
  template: `
    @if (!view().shown) {
      <p class="note" data-testid="labelled-withheld">{{ view().withheldReason }}</p>
    } @else {
      <p class="note">{{ view().caveat }} Labeller version {{ view().labellerVersion }}.</p>
      <div class="grid">
        <table class="mini" data-testid="labelled-agreement">
          <thead><tr><th>Search format</th><th class="num">Same</th><th class="num">Other</th><th class="num">Mixed</th>
            <th class="num">None</th><th class="num">Too few labels</th><th class="num">Agreement</th></tr></thead>
          <tbody>
            @for (a of view().agreement; track a.formatId) {
              <tr><td>{{ name(a.formatId, a.key) }}</td><td class="num">{{ a.same }}</td><td class="num">{{ a.other }}</td>
                <td class="num">{{ a.mixed }}</td><td class="num">{{ a.none }}</td><td class="num">{{ a.tooFewLabels }}</td>
                <td class="num">{{ a.agreement === null ? 'n/a' : pct(a.agreement) }}</td></tr>
            }
          </tbody>
        </table>
        <table class="mini" data-testid="labelled-rates">
          <thead><tr><th>Labelled format</th><th class="num">Our estimate</th><th class="num">Range</th><th class="num">Channels</th></tr></thead>
          <tbody>
            @for (r of view().rows; track r.formatId) {
              <tr><td>{{ r.name }}</td><td class="num">{{ r.headline.n ? pct(r.headline.estimate) : 'n/a' }}</td>
                <td class="num">{{ r.headline.n ? range(r.headline) : '' }}</td><td class="num">{{ r.headline.n }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  styles: [`
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 20px; }
    .note { color: var(--text-secondary); font-size: 12px; margin: 0 0 10px; }
    .mini { width: 100%; border-collapse: collapse; font-size: 13px; }
    .mini th { text-align: left; font-weight: 500; color: var(--text-secondary); font-size: 11px; padding: 4px 6px; border-bottom: 1px solid var(--surface-border); }
    .mini td { padding: 5px 6px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 45%, transparent); color: var(--text-primary); }
    .num { font-family: var(--font-mono); text-align: right; }
    th.num { text-align: right; }
  `],
})
export class ResultsLabelledComponent {
  readonly view = input.required<LabelledView>();
  readonly pct = pct;
  readonly range = range;

  private readonly names = computed(() => new Map(this.view().rows.map(r => [r.formatId, r.name])));

  name(formatId: string, key: string): string {
    return this.names().get(formatId) ?? key;
  }
}
