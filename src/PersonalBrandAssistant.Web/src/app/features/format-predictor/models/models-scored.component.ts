import { Component, input } from '@angular/core';
import { VerdictFigures } from './models.model';

/** Who was scored: the test channels, and why each one left out was left out. */
@Component({
  selector: 'app-models-scored',
  standalone: true,
  template: `
    <ul class="plain" data-testid="scored-counts">
      <li>{{ c().testChannels.toLocaleString('en-US') }} test channels, {{ c().scored.toLocaleString('en-US') }} scored
        ({{ c().minimumScored.toLocaleString('en-US') }} needed for a verdict).</li>
      <li>{{ c().missingResult }} missing, overdue or still running at scoring.</li>
      <li>{{ c().poorlyWatched }} poorly watched.</li>
      <li>{{ c().crossedChange }} crossed a view-count change; {{ c().laterEpoch }} in a later view-count period than training.</li>
      <li>{{ c().missingPrediction }} without every prediction saved in time.</li>
      <li>{{ c().labelsLeftOut }} labels from labeller versions the freeze didn't accept, treated as missing.</li>
    </ul>
    @if (figures().viewCountEpochs.length) {
      <p class="sub" data-testid="scored-epochs">Scored with these view-count change dates:
        {{ figures().viewCountEpochs.join(', ') }}.</p>
    }
  `,
  styleUrl: './models.scss',
})
export class ModelsScoredComponent {
  readonly figures = input.required<VerdictFigures>();

  c() {
    return this.figures().counts;
  }
}
