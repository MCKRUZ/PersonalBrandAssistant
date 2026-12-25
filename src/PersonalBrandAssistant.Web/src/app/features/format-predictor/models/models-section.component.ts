import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormatPredictorModelsService } from './models.service';
import { FormatPredictorModels } from './models.model';
import { dateOf, findGain, firstSentence, gainText } from './models-format';
import { ModelsGatesComponent } from './models-gates.component';
import { ModelsFreezeComponent } from './models-freeze.component';
import { ModelsFiguresComponent } from './models-figures.component';
import { ModelsSplitsComponent } from './models-splits.component';
import { ModelsScoredComponent } from './models-scored.component';
import { ModelsOwnerComponent } from './models-owner.component';

export const MODELS_FIXTURE_BANNER = 'Synthetic data: these figures prove the method, not the formats.';
export const NOT_YET_ANSWERED =
  'Not yet answered by a model. Until one is, B1, the format alone, is in use: the format table at the top of this page, '
  + 'which says whether it has enough results yet.';

/** The Models section of the results page (slice 7 plan 6), owner's question first: "should I start this?" is
 *  answered up front, and the evidence behind it sits in drawers. It loads on its own, so a failure here leaves the
 *  rest of the page standing. */
@Component({
  selector: 'app-results-models',
  standalone: true,
  imports: [ModelsGatesComponent, ModelsFreezeComponent, ModelsFiguresComponent, ModelsSplitsComponent, ModelsScoredComponent,
    ModelsOwnerComponent],
  templateUrl: './models-section.component.html',
  styleUrl: './models.scss',
})
export class ResultsModelsComponent implements OnInit {
  private readonly service = inject(FormatPredictorModelsService);
  readonly models = signal<FormatPredictorModels | null>(null);
  readonly error = signal<string | null>(null);
  readonly fixtureBanner = MODELS_FIXTURE_BANNER;
  readonly notYetAnswered = NOT_YET_ANSWERED;
  readonly firstSentence = firstSentence;

  /** The colour of the lead verdict: Model A shipped, B1 stays, or the freeze is blocked. */
  readonly verdictClass = computed(() => {
    const m = this.models();
    if (m?.stage === 'Blocked') {
      return 'blocked';
    }
    if (m?.stage !== 'Scored') {
      return '';
    }
    return m.verdict?.modelA === 'Ships' ? 'ships' : 'stays';
  });

  readonly freezePeek = computed(() => {
    const f = this.models()?.freeze;
    if (!f) {
      return '';
    }
    const scored = this.models()?.verdict?.scoredAt;
    return scored
      ? `Frozen ${dateOf(f.frozenAt)}, scored ${dateOf(scored)}`
      : `Frozen ${dateOf(f.frozenAt)}, scoring ${dateOf(f.scoreAt)}${f.closed ? '' : ' at the latest'}`;
  });

  /** The two gains Model A's verdict turns on, at the ship level. */
  readonly figuresPeek = computed(() => {
    const figures = this.models()?.verdict?.figures;
    const level = figures?.levels.find(l => l.level === figures.headlineLevel);
    const vsB1 = level && findGain(level.gains, 'A', 'B1');
    const vsA0 = level && findGain(level.gains, 'A', 'A0');
    return vsB1 && vsA0 ? `A vs B1 ${gainText(vsB1.gain.value)}, A vs A0 ${gainText(vsA0.gain.value)}` : 'nothing scored';
  });

  ngOnInit(): void {
    this.service.get().subscribe({
      next: m => this.models.set(m),
      error: (e: HttpErrorResponse) =>
        this.error.set(e.status === 0 ? 'The server could not be reached, so the Models section is missing.'
          : 'The Models section could not be loaded.'),
    });
  }
}
