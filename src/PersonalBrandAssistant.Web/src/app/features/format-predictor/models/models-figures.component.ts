import { Component, computed, input, signal } from '@angular/core';
import { GainFigure, LevelFigures, ModelKind, VerdictFigures } from './models.model';
import {
  DISPLAY_RANGE, MODEL_TEXT, axisAt, chanceText, comparisonText, gainAxis, gainRole, gainText, levelsShipFirst, modelName, rangedGain, tailRange,
} from './models-format';
import { views } from '../results/results-format';

/** How the frozen models did on the test channels, one level at a time: Brier scores with calibration, the paired
 *  gains the ship rule reads, and calibration groups. Only the headline level decides anything (plan 5.3). */
@Component({
  selector: 'app-models-figures',
  standalone: true,
  template: `
    <div class="pickers" role="group" aria-label="View level">
      @for (l of ordered(); track l.level) {
        <button type="button" [attr.aria-pressed]="l.level === shown().level" (click)="choose(l.level)"
          [attr.data-testid]="'level-' + l.level">{{ views(l.level) }} views{{ l.level === figures().headlineLevel ? ' (ship level)' : '' }}</button>
      }
    </div>
    @if (shown(); as l) {
      @if (l.level !== figures().headlineLevel) {
        <p class="sub" data-testid="reported-only">Reported only, never used to ship: the ship rule reads {{ views(figures().headlineLevel) }} views.</p>
      }
      @if (l.channels === 0) {
        <p data-testid="none-scored">No test channel was scored at {{ views(l.level) }} views.</p>
      } @else {
        <div class="scroll"><table class="names" data-testid="brier">
          <thead><tr><th>Model</th><th class="num">Brier score (lower is better)</th><th class="num">Mean predicted</th>
            <th class="num">Observed</th></tr></thead>
          <tbody>
            @for (b of l.brier; track b.model) {
              <tr><td>{{ modelName(b.model) }}</td><td class="num">{{ b.score.value.toFixed(4) }}
                  <div class="range">{{ b.score.low.toFixed(4) }} to {{ b.score.high.toFixed(4) }}</div></td>
                @if (calibration(l, b.model); as c) {
                  <td class="num">{{ pct(c.meanPredicted) }}</td>
                  <td class="num">{{ pct(c.observed.value) }}<div class="range">{{ pct(c.observed.low) }} to {{ pct(c.observed.high) }}</div></td>
                } @else { <td class="num"></td><td class="num"></td> }
              </tr>
            }
          </tbody>
        </table></div>
        <p class="sub">Under each figure, its {{ display }} range.</p>
        <ul class="plain sub">
          @for (k of kinds; track k) { <li><strong>{{ modelName(k) }}:</strong> {{ modelText[k] }}.</li> }
        </ul>

        <h3>Paired gains, {{ tail() }} range</h3>
        <div class="scroll"><table class="names" data-testid="gains">
          <thead><tr><th>Comparison</th><th class="num">Gain</th><th class="num">{{ tail() }} range</th><th>Range against zero</th>
            <th>Reads as</th><th>Role</th></tr></thead>
          <tbody>
            @for (g of l.gains; track comparisonText(g)) {
              <tr><td>{{ comparisonText(g) }}</td>
                <td class="num" [class.pos]="g.gain.low > 0" [class.neg]="g.gain.high < 0">{{ gainText(g.gain.value) }}</td>
                <td class="num range">{{ rangedGain(g.gain) }}</td>
                <td><div class="bar" aria-hidden="true"><span class="zero" [style.left]="at(0, l)"></span>
                  <i [style.left]="at(g.gain.low, l)" [style.width]="width(g, l)"></i><b [style.left]="at(g.gain.value, l)"></b></div></td>
                <td>{{ reading(g) }}</td>
                <td class="sub">{{ l.level === figures().headlineLevel ? gainRole(g, figures()) : 'reported only' }}</td></tr>
            }
          </tbody>
        </table></div>
        <p class="ours">Our derived figures, from {{ l.channels.toLocaleString('en-US') }} scored channels. Gain = the
          comparison model's squared error minus the candidate's, per channel, averaged; above zero, the candidate predicted better.</p>

        <h3>Calibration: each model's predictions in equal groups</h3>
        <div class="mini-grid" data-testid="bins">
          @for (c of l.calibration; track c.model) {
            <table>
              <thead><tr><th>{{ modelName(c.model) }}</th><th class="num">Predicted</th><th class="num">Observed</th><th class="num">Channels</th></tr></thead>
              <tbody>
                @for (bin of c.bins; track $index) {
                  <tr><td>Group {{ $index + 1 }}</td><td class="num">{{ pct(bin.predicted) }}</td><td class="num">{{ pct(bin.observed) }}</td>
                    <td class="num">{{ bin.channels }}</td></tr>
                }
              </tbody>
            </table>
          }
        </div>
      }
    }
  `,
  styleUrl: './models.scss',
})
export class ModelsFiguresComponent {
  readonly figures = input.required<VerdictFigures>();
  readonly display = DISPLAY_RANGE;
  readonly kinds: ModelKind[] = ['B1', 'A0', 'A', 'B'];
  readonly modelText = MODEL_TEXT;
  readonly comparisonText = comparisonText;
  readonly gainRole = gainRole;
  readonly gainText = gainText;
  readonly rangedGain = rangedGain;
  readonly modelName = modelName;
  readonly pct = chanceText;
  readonly views = views;

  private readonly picked = signal<number | null>(null);

  readonly ordered = computed(() => levelsShipFirst(this.figures()));
  readonly shown = computed(() => this.ordered().find(l => l.level === this.picked()) ?? this.ordered()[0] ?? null);
  readonly tail = computed(() => tailRange(this.figures().rangeTail));
  private readonly axes = computed(() => new Map(this.figures().levels.map(l => [l.level, gainAxis(l.gains.map(g => g.gain))])));

  choose(level: number): void {
    this.picked.set(level);
  }

  calibration(l: LevelFigures, model: ModelKind) {
    return l.calibration.find(c => c.model === model) ?? null;
  }

  reading(g: GainFigure): string {
    if (g.gain.low > 0) {
      return `${modelName(g.candidate)} better`;
    }
    return g.gain.high < 0 ? `${modelName(g.comparison)} better` : "can't tell apart";
  }

  at(v: number, l: LevelFigures): string {
    return axisAt(v, this.axes().get(l.level)!);
  }

  width(g: GainFigure, l: LevelFigures): string {
    const axis = this.axes().get(l.level)!;
    return `${((g.gain.high - g.gain.low) / (axis.hi - axis.lo)) * 100}%`;
  }
}
