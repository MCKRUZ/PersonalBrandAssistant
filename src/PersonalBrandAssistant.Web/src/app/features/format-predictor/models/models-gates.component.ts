import { Component, input } from '@angular/core';
import { FreezeGate, LevelFit } from './models.model';
import { shareText } from './models-format';
import { views } from '../results/results-format';
import { ModelsLevelsComponent } from './models-levels.component';

/** The two freeze gates before the freeze: enough finished training channels and successes, and enough usable
 *  labels. Each tile shows what it has, what it needs, and a meter with the bar marked. */
@Component({
  selector: 'app-models-gates',
  standalone: true,
  imports: [ModelsLevelsComponent],
  template: `
    <div class="tiles">
      <div class="tile" data-testid="gate-training">
        <div class="k">Finished training channels</div>
        <div class="v">{{ gate().trainingChannels.toLocaleString('en-US') }} <span class="sub">needs {{ gate().trainingNeeded.toLocaleString('en-US') }}</span></div>
        <div class="meter" aria-hidden="true"><i [style.width]="fill(gate().trainingChannels, gate().trainingNeeded)"></i>
          <span class="need" [style.left]="mark(gate().trainingChannels, gate().trainingNeeded)"></span></div>
      </div>
      <div class="tile" data-testid="gate-successes">
        <div class="k">Successes at {{ views(level()) }} views</div>
        <div class="v">{{ gate().successes }} <span class="sub">needs {{ gate().successesNeeded }}</span></div>
        <div class="meter" aria-hidden="true"><i [style.width]="fill(gate().successes, gate().successesNeeded)"></i>
          <span class="need" [style.left]="mark(gate().successes, gate().successesNeeded)"></span></div>
      </div>
      <div class="tile" data-testid="gate-labels">
        <div class="k">Usable labels (channels that posted early)</div>
        @if (!gate().labelGateApplies) {
          <div class="v">Exempt</div>
          <div class="s">Synthetic data uses every label. On real data only labeller versions that passed the hand check count.</div>
        } @else if (gate().labelShare === null) {
          <div class="v">None yet</div>
          <div class="s">No training channel has posted an early video yet.</div>
        } @else {
          <div class="v">{{ shareText(gate().labelShare!) }} <span class="sub">needs {{ shareText(gate().labelShareNeeded) }}</span></div>
          <div class="meter" aria-hidden="true"><i [style.width]="gate().labelShare! * 100 + '%'"></i>
            <span class="need" [style.left]="gate().labelShareNeeded * 100 + '%'"></span></div>
          <div class="s">{{ gate().withUsableLabel }} of {{ gate().withEarlyVideo }}, from labeller versions that passed the hand check</div>
        }
      </div>
    </div>
    <h3>Levels</h3>
    <app-models-levels [levels]="levels()" [frozen]="false" [minimum]="gate().successesNeeded" />
  `,
  styleUrl: './models.scss',
})
export class ModelsGatesComponent {
  readonly gate = input.required<FreezeGate>();
  readonly levels = input.required<LevelFit[]>();
  readonly level = input.required<number>();
  readonly shareText = shareText;
  readonly views = views;

  /** The meter runs a little past the larger of have and need, so the bar mark is never at the very edge. */
  fill(have: number, need: number): string {
    return `${Math.min(100, (have / this.top(have, need)) * 100)}%`;
  }

  mark(have: number, need: number): string {
    return `${(need / this.top(have, need)) * 100}%`;
  }

  private top(have: number, need: number): number {
    return Math.max(have, need, 1) * 1.15;
  }
}
