import { Component, computed, input } from '@angular/core';
import { FreezeFacts, LevelFit } from './models.model';
import { dateOf, daysBetween } from './models-format';
import { ModelsLevelsComponent } from './models-levels.component';

/** The freeze and its test: when it froze, whether test enrolment is still open, how many test channels have
 *  finished, and the one scoring date, fixed by a rule at the freeze. */
@Component({
  selector: 'app-models-freeze',
  standalone: true,
  imports: [ModelsLevelsComponent],
  template: `
    <div class="tiles">
      <div class="tile" data-testid="freeze-frozen">
        <div class="k">Frozen on</div>
        <div class="v">{{ dateOf(freeze().frozenAt) }}</div>
        <div class="s">{{ freeze().trainingChannels.toLocaleString('en-US') }} training channels; {{ labels() }}</div>
      </div>
      <div class="tile" data-testid="freeze-enrolment">
        @if (freeze().closed) {
          <div class="k">Test enrolment closed</div>
          <div class="v">{{ dateOf(freeze().closeAt) }}</div>
          <div class="s">{{ freeze().closeReason === 'SlotsFull'
            ? 'Every format filled its ' + freeze().slotsPerFormat + ' slots, training channels included.'
            : 'The latest close date was reached.' }}</div>
        } @else {
          <div class="k">Test enrolment</div>
          <div class="v">Open</div>
          <div class="s">Closes when every format has {{ freeze().slotsPerFormat }} enrolled channels, training ones included, or on
            {{ dateOf(freeze().testCloseBy) }} at the latest.</div>
        }
      </div>
      <div class="tile" data-testid="freeze-finished">
        <div class="k">Test channels finished</div>
        <div class="v">{{ freeze().testFinished.toLocaleString('en-US') }} <span class="sub">of
          {{ freeze().testChannels.toLocaleString('en-US') }}{{ freeze().closed ? '' : ' so far' }}</span></div>
        <div class="meter" aria-hidden="true"><i [style.width]="finishedShare()"></i></div>
      </div>
      <div class="tile" data-testid="freeze-scoring">
        @if (scoredAt(); as at) {
          <div class="k">Scored, once</div>
          <div class="v">{{ dateOf(at) }}</div>
          <div class="s">Due {{ dateOf(freeze().scoreAt) }}, {{ days() }} days after enrolment closed, by a rule fixed at
            the freeze.</div>
        } @else {
          <div class="k">Scoring, once</div>
          <div class="v">{{ dateOf(freeze().scoreAt) }}</div>
          <div class="s">{{ freeze().closed ? '' : 'At the latest. ' }}{{ days() }} days after enrolment closes, by a rule
            fixed at the freeze; nobody picks the date.</div>
        }
      </div>
    </div>
    <h3>Levels</h3>
    <app-models-levels [levels]="levels()" [frozen]="true" />
  `,
  styleUrl: './models.scss',
})
export class ModelsFreezeComponent {
  readonly freeze = input.required<FreezeFacts>();
  readonly levels = input.required<LevelFit[]>();
  readonly synthetic = input.required<boolean>();
  readonly scoredAt = input<string | null>(null);
  readonly dateOf = dateOf;

  readonly days = computed(() => daysBetween(this.freeze().closeAt, this.freeze().scoreAt));
  readonly finishedShare = computed(() => {
    const f = this.freeze();
    return `${f.testChannels ? (f.testFinished / f.testChannels) * 100 : 0}%`;
  });

  /** Synthetic data is exempt from the label check; real data uses only versions that passed the hand check. */
  readonly labels = computed(() => {
    const accepted = this.freeze().acceptedLabellerVersions;
    if (this.synthetic()) {
      return 'synthetic data, so every label was used.';
    }
    return accepted.length
      ? `labels from labeller ${accepted.length === 1 ? 'version' : 'versions'} ${accepted.join(', ')}.`
      : 'no labeller version had passed the hand check, so no labels were used.';
  });
}
