import { Component, computed, input } from '@angular/core';
import { GainFigure, LevelFigures, ModelKind, VerdictFigures } from './models.model';
import { findGain, gainText, levelsShipFirst, rangedGain, tailRange } from './models-format';
import { views } from '../results/results-format';

const COMPARISONS: [ModelKind, ModelKind][] = [['A', 'B1'], ['A', 'A0'], ['B', 'A'], ['B', 'B1'], ['A0', 'B1']];
const SPLIT_TEXT: Record<string, string> = {
  Shorts: 'Early videos mostly Shorts',
  Long: 'Early videos mostly long',
  Unknown: 'Early video length unknown or evenly split',
};

interface SplitRow {
  name: string;
  channels: number;
  gains: GainFigure[];
}

/** Every gain again for Shorts-led, long-led and unknown-length channels, and with missing results counted as
 *  failures. All reported, never used to ship (plan 5.3). */
@Component({
  selector: 'app-models-splits',
  standalone: true,
  template: `
    @for (l of rows(); track l.level) {
      <h3>{{ views(l.level) }} views{{ l.level === figures().headlineLevel ? ' (ship level)' : '' }}</h3>
      <div class="scroll"><table [attr.data-testid]="'splits-' + l.level">
        <thead><tr><th>Channels</th><th class="num">Count</th>
          @for (c of comparisons; track $index) { <th class="num">{{ c[0] }} vs {{ c[1] }}</th> }
        </tr></thead>
        <tbody>
          @for (r of l.rows; track r.name) {
            <tr><td>{{ r.name }}</td><td class="num">{{ r.channels.toLocaleString('en-US') }}</td>
              @for (c of comparisons; track $index) {
                @if (gain(r, c); as g) {
                  <td class="num">{{ gainText(g.gain.value) }}<div class="range">{{ rangedGain(g.gain) }}</div></td>
                } @else { <td class="num range">none</td> }
              }
            </tr>
          }
        </tbody>
      </table></div>
    }
    <p class="ours">Our derived figures. Each gain with its {{ tail() }} range under it; above zero, the first model predicted
      better. A group with no channels has none.</p>
  `,
  styleUrl: './models.scss',
})
export class ModelsSplitsComponent {
  readonly figures = input.required<VerdictFigures>();
  readonly comparisons = COMPARISONS;
  readonly gainText = gainText;
  readonly rangedGain = rangedGain;
  readonly views = views;

  readonly tail = computed(() => tailRange(this.figures().rangeTail));
  readonly rows = computed(() => levelsShipFirst(this.figures()).map(l => ({ level: l.level, rows: this.levelRows(l) })));

  gain(r: SplitRow, c: [ModelKind, ModelKind]): GainFigure | null {
    return findGain(r.gains, c[0], c[1]);
  }

  private levelRows(l: LevelFigures): SplitRow[] {
    const splits = l.splits.map(s => ({ name: SPLIT_TEXT[s.split] ?? s.split, channels: s.channels, gains: s.gains }));
    return [...splits, { name: 'Worst case: missing results count as failures', channels: l.worstCaseChannels, gains: l.worstCase }];
  }
}
