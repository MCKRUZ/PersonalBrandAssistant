import { Component, input } from '@angular/core';
import { Split } from './results.model';
import { leftOut, pct, range } from './results-format';

/** The same channels cut other ways: Shorts against long videos (by format and by what each channel posted), by
 *  level, on-time readings only, and posting pace. Unpooled, so they never name a format. */
@Component({
  selector: 'app-results-splits',
  standalone: true,
  template: `
    <div class="grid">
      @for (s of splits(); track s.name) {
        <div [attr.data-testid]="'split-' + $index">
          <h3>{{ s.name }}</h3>
          <p class="note">{{ s.description }}</p>
          <table class="mini">
            <tbody>
              @for (r of s.rows; track r.label) {
                <tr><td class="label">{{ r.label }}<div class="sub">{{ leftOut(r.rate) }}</div></td>
                  <td class="num">{{ r.rate.n ? pct(r.rate.estimate) : 'no result yet' }}</td>
                  <td class="num sub">{{ r.rate.n ? range(r.rate) : '' }}</td>
                  <td class="num sub">n {{ r.rate.n }}, {{ r.rate.failures }} failed</td></tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
  styles: [`
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(440px, 1fr)); gap: 20px; }
    h3 { font-size: 12px; font-weight: 500; text-transform: uppercase; color: var(--text-secondary); margin: 0 0 4px; }
    .note { color: var(--text-secondary); font-size: 12px; margin: 0 0 8px; }
    .mini { width: 100%; border-collapse: collapse; font-size: 13px; }
    .mini td { padding: 5px 6px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 45%, transparent); color: var(--text-primary); }
    .num { font-family: var(--font-mono); text-align: right; white-space: nowrap; }
    .sub { color: var(--text-secondary); font-size: 11px; }
    .label { min-width: 130px; }
  `],
})
export class ResultsSplitsComponent {
  readonly splits = input.required<Split[]>();
  readonly pct = pct;
  readonly range = range;
  readonly leftOut = leftOut;
}
