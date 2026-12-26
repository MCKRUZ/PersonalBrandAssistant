import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { FormatPredictorResultsService } from './results.service';
import { FormatPredictorResults, ResultsQuery, SpreadTest } from './results.model';
import { epochLabel, leftOut, pct, range, rateLine, views } from './results-format';
import { ResultsFormatTableComponent } from './results-format-table.component';
import { ResultsFunnelComponent } from './results-funnel.component';
import { ResultsLabelledComponent } from './results-labelled.component';
import { ResultsSplitsComponent } from './results-splits.component';
import { ResultsModelsComponent } from '../models/models-section.component';
import { ResultsOwnerComponent } from '../owner/owner-section.component';

export const FIXTURE_BANNER = 'Synthetic data: these rates prove the method, not the formats.';

/** The spread test runs on the headline view only (the headline level on the default period). p keeps three
 *  decimals: the smallest p a run can give is 1 / (runs + 1), never zero, and a p just under the bar must not round
 *  up to it. */
export function spreadSentence(s: SpreadTest, onHeadlineView: boolean): string {
  if (!onHeadlineView) {
    return 'Run only on the headline view: the headline level on the default period.';
  }
  if (s.skipped) {
    return 'Not run: it needs at least two formats with results, with some channels succeeding and some failing.';
  }
  const p = s.p.toFixed(3);
  const detail = `p = ${p} from ${s.runs} runs; the bar is p under ${s.alpha.toFixed(2)}`;
  return s.detected
    ? `The formats differ by more than chance would explain (${detail}).`
    : `We can't yet tell the formats apart from chance (${detail}).`;
}

/** The results page: which formats have the best odds, how sure we are, and what would change our minds. Every
 *  figure is our own estimate from our own readings, never a YouTube figure. */
@Component({
  selector: 'app-format-predictor-results',
  standalone: true,
  imports: [DatePipe, ResultsFormatTableComponent, ResultsFunnelComponent, ResultsLabelledComponent, ResultsSplitsComponent,
    ResultsModelsComponent, ResultsOwnerComponent],
  templateUrl: './results.component.html',
  styleUrl: './results.component.scss',
})
export class FormatPredictorResultsComponent implements OnInit {
  private readonly service = inject(FormatPredictorResultsService);
  readonly fixtureBanner = FIXTURE_BANNER;
  readonly results = signal<FormatPredictorResults | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly pct = pct;
  readonly range = range;
  readonly rateLine = rateLine;
  readonly leftOut = leftOut;
  readonly views = views;
  readonly spreadSentence = spreadSentence;

  readonly firstBoundary = computed(() => this.results()?.epochs.find(e => e.startedOn)?.startedOn ?? null);
  readonly bestName = computed(() => this.results()?.verdict.bestFormatName ?? null);
  readonly missing = computed(() => this.results()?.funnel.overall.missingByWindowVideos ?? null);
  readonly onHeadlineView = computed(() => {
    const r = this.results();
    return !!r && r.isHeadlineView && r.epochs.some(e => e.isDefault && e.startedOn === r.epoch);
  });
  readonly withResults = computed(() => this.results()?.formats.filter(f => f.rates.headline.n > 0) ?? []);
  readonly emptyCount = computed(() => (this.results()?.formats.length ?? 0) - this.withResults().length);

  ngOnInit(): void {
    this.load({});
  }

  epochText(index: number): string {
    const epoch = this.results()!.epochs[index];
    return epochLabel(epoch, this.firstBoundary());
  }

  chooseLevel(value: string): void {
    this.load({ level: Number(value), epoch: this.results()?.epoch ?? null });
  }

  chooseEpoch(value: string): void {
    this.load({ level: this.results()?.level, epoch: value || null });
  }

  private load(query: ResultsQuery): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.get(query).subscribe({
      next: r => {
        this.results.set(r);
        this.loading.set(false);
      },
      error: (e: HttpErrorResponse) => {
        this.error.set(this.message(e));
        this.loading.set(false);
      },
    });
  }

  private message(e: HttpErrorResponse): string {
    // A 400 carries the server's reasons as a list of messages.
    if (Array.isArray(e.error) && e.error.length) {
      return e.error.join(' ');
    }
    return e.status === 0 ? 'The server could not be reached.' : 'The results could not be loaded.';
  }
}
