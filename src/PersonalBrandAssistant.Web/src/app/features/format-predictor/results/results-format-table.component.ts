import { Component, computed, input } from '@angular/core';
import { FormatRow, ThreeWays } from './results.model';
import { LENGTH_TEXT, barScale, barSpan, pct, range } from './results-format';

/** Every format, sorted as the server sends it (fitted formats by estimate, empty formats last). Each range bar is
 *  drawn on one shared axis, over a band showing the all-format range. AI feasibility and work per video sit
 *  beside the odds and are never blended into them. */
@Component({
  selector: 'app-results-format-table',
  standalone: true,
  template: `
    <div class="scroll">
      <table class="data-table" data-testid="format-table">
        <thead>
          <tr>
            <th>Format</th>
            <th>Our estimate</th>
            <th class="bar-head">Range (band: all formats {{ allRange() }})</th>
            <th class="num">Channels</th>
            <th class="num" title="Quitters (fewer than 3 uploads) left out">Without quitters</th>
            <th class="num" title="Missing results counted as failures">Worst case</th>
            <th class="num">Chance best</th>
            <th class="num" title="Our rating, 1 to 5">AI can make it</th>
            <th class="num" title="Our rating, 1 to 5">Work per video</th>
            <th class="num">Median age at enrolment</th>
            <th class="num" title="More channels its own range needs to shrink to 5 points either way">To settle</th>
          </tr>
        </thead>
        <tbody>
          @for (f of formats(); track f.formatId) {
            <tr [class.best]="f.formatId === bestFormatId()" [attr.data-testid]="'row-' + f.key">
              <td>
                <div class="name">{{ f.name }}@if (f.formatId === bestFormatId()) { <span class="tag">best odds</span> }</div>
                <div class="sub">{{ lengthText[f.expectedLength] }}@if (!f.isActive) { , retired }</div>
              </td>
              @if (f.rates.headline.n > 0) {
                <td><span class="num strong">{{ pct(f.rates.headline.estimate) }}</span>
                  <span class="sub"> {{ range(f.rates.headline) }}</span>
                  @if (!f.rates.headline.pooled) { <div class="sub">not pooled</div> }
                </td>
                <td class="bar-cell">
                  <div class="axis">
                    <div class="band" [style.left]="band().left" [style.width]="band().width"></div>
                    <div class="span" [style.left]="span(f).left" [style.width]="span(f).width"></div>
                    <div class="mark" [style.left]="mark(f)"></div>
                  </div>
                </td>
                <td class="num">{{ f.rates.headline.n }}
                  <div class="sub">{{ f.rates.headline.failures }} failed, {{ f.rates.headline.quitters }} quit
                    ({{ f.rates.headline.quitterSuccesses }} of them succeeded)</div>
                </td>
                <td class="num">{{ pct(f.rates.optimistic.estimate) }}<div class="sub">n {{ f.rates.optimistic.n }}</div></td>
                <td class="num">{{ pct(f.rates.worstCase.estimate) }}<div class="sub">n {{ f.rates.worstCase.n }}</div></td>
                <td class="num">{{ pct(f.chanceBest) }}</td>
              } @else {
                <td colspan="6" class="sub">No channel in this format has a result yet.</td>
              }
              <td class="num">{{ f.aiFeasibility }}@if (f.ratingStatus === 'Proposed') { <span class="sub"> proposed</span> }</td>
              <td class="num">{{ f.workPerVideo }}</td>
              <td class="num">{{ f.medianAgeAtEnrolmentDays === null ? 'n/a' : f.medianAgeAtEnrolmentDays + ' days' }}</td>
              <td class="num">{{ f.channelsToSettle }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
  styles: [`
    .scroll { overflow-x: auto; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 13px; }
    .data-table th { text-align: left; font-weight: 500; color: var(--text-secondary); font-size: 11px; text-transform: uppercase; padding: 8px 10px; border-bottom: 1px solid var(--surface-border); vertical-align: bottom; }
    .data-table td { padding: 9px 10px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 55%, transparent); color: var(--text-primary); vertical-align: top; }
    .num { font-family: var(--font-mono); text-align: right; white-space: nowrap; }
    th.num { text-align: right; }
    .strong { font-weight: 600; }
    .sub { color: var(--text-secondary); font-size: 11px; font-family: inherit; }
    .name { font-weight: 500; }
    .tag { margin-left: 8px; padding: 1px 7px; border-radius: 999px; font-size: 10px; background: color-mix(in srgb, var(--brand-primary) 22%, transparent); color: var(--text-primary); }
    tr.best td { background: color-mix(in srgb, var(--brand-primary) 7%, transparent); }
    .bar-head { min-width: 180px; }
    .bar-cell { min-width: 180px; vertical-align: middle; }
    .axis { position: relative; height: 14px; border-radius: 3px; background: color-mix(in srgb, var(--surface-border) 45%, transparent); }
    .band { position: absolute; top: 0; bottom: 0; background: color-mix(in srgb, var(--text-secondary) 22%, transparent); }
    .span { position: absolute; top: 4px; height: 6px; border-radius: 3px; background: var(--brand-primary); }
    .mark { position: absolute; top: 1px; width: 2px; height: 12px; margin-left: -1px; background: var(--text-primary); }
  `],
})
export class ResultsFormatTableComponent {
  readonly formats = input.required<FormatRow[]>();
  readonly b0 = input.required<ThreeWays>();
  readonly bestFormatId = input<string | null>(null);

  readonly pct = pct;
  readonly range = range;
  readonly lengthText = LENGTH_TEXT;

  readonly scale = computed(() =>
    barScale([this.b0().headline.high, ...this.formats().filter(f => f.rates.headline.n > 0).map(f => f.rates.headline.high)]));
  readonly band = computed(() => barSpan(this.b0().headline.low, this.b0().headline.high, this.scale()));
  readonly allRange = computed(() => range(this.b0().headline));

  span(f: FormatRow) {
    return barSpan(f.rates.headline.low, f.rates.headline.high, this.scale());
  }

  mark(f: FormatRow): string {
    return `${Math.min(1, f.rates.headline.estimate / this.scale()) * 100}%`;
  }
}
