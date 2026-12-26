import { Component, input } from '@angular/core';
import { LevelFit } from './models.model';
import { views } from '../results/results-format';

/** Which view levels get models. Before the freeze, successes so far against the minimum; after it, what was fitted. */
@Component({
  selector: 'app-models-levels',
  standalone: true,
  template: `
    <ul class="plain" data-testid="levels-fit">
      @for (l of levels(); track l.level) {
        <li>{{ views(l.level) }} views:
          @if (frozen()) {
            @if (l.fitted) { fitted on {{ l.successes }} successes } @else { <span class="neg">{{ l.note }}</span> }
          } @else if ((l.successes ?? 0) >= minimum()) {
            {{ l.successes }} successes so far, enough to fit
          } @else {
            <span class="neg">{{ l.successes ?? 0 }} successes so far, {{ minimum() }} needed to fit</span>
          }
        </li>
      }
    </ul>
  `,
  styleUrl: './models.scss',
})
export class ModelsLevelsComponent {
  readonly levels = input.required<LevelFit[]>();
  readonly frozen = input.required<boolean>();
  /** The successes a level needs before it gets a model; only read before the freeze. */
  readonly minimum = input(0);
  readonly views = views;
}
