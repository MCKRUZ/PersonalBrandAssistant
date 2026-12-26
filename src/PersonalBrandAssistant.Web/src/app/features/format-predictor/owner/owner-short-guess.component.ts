import { Component, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { pct } from '../results/results-format';
import { dateOf } from '../models/models-format';
import { OwnerChannelsService } from './owner.service';
import { ShortGuessCheck, ShortGuessError } from './owner.model';

export const SHORT_GUESS_FAILED = 'The Short-guess check could not be run.';

/** Does "this many seconds or less" really mean a Short, on the owner's connected channel? Runs only when asked,
 *  because each run spends the owner's Google quota; the server keeps a good answer for 10 minutes. */
@Component({
  selector: 'app-owner-short-guess',
  standalone: true,
  template: `
    <p class="sub">Compares the study's length rule with YouTube's own label for the most-viewed videos on the channel you
      connected for analytics. Nothing is saved. A repeat within 10 minutes shows the last answer.</p>
    @if (check(); as c) {
      <div class="scroll">
        <table data-testid="short-guess-table">
          <tr><th></th><th class="num">YouTube says Short</th><th class="num">YouTube says long</th><th class="num">Wrong</th></tr>
          <tr><td>Guessed Short (up to {{ c.maxSeconds }} s)</td><td class="num">{{ c.counts.shortsGuessedShort }}</td>
            <td class="num">{{ c.counts.longGuessedShort }}</td><td class="num" data-testid="short-guess-wrong-short">{{ wrong(c.guessedShort) }}</td></tr>
          <tr><td>Guessed long</td><td class="num">{{ c.counts.shortsGuessedLong }}</td>
            <td class="num">{{ c.counts.longGuessedLong }}</td><td class="num" data-testid="short-guess-wrong-long">{{ wrong(c.guessedLong) }}</td></tr>
        </table>
      </div>
      <p class="sub" data-testid="short-guess-left-out">Left out: {{ c.liveStreams }} live streams, {{ c.stories }} stories,
        {{ c.unspecified }} unlabelled, {{ c.noLength }} with no length. {{ c.uploads }} uploads listed{{ c.uploadsCapped ? ' (stopped at the cap)' : '' }},
        {{ c.reported }} in the report, {{ c.noAnalyticsRow }} with no report row. Videos from {{ c.from }} to {{ c.to }}.</p>
      <ul class="plain">@for (l of c.limits; track l) { <li class="sub">{{ l }}</li> }</ul>
      <p class="ours">Worked out {{ dateOf(c.computedAt) }}. Ranges are 90%.</p>
    }
    @if (error()) { <p class="error" role="alert" data-testid="short-guess-error">{{ error() }}</p> }
    <button type="button" class="btn quiet" data-testid="short-guess-run" [disabled]="busy()" (click)="run()">
      {{ busy() ? 'Asking YouTube…' : check() ? 'Run the check again' : 'Run the check' }}
    </button>`,
  styleUrls: ['../models/models.scss', './owner.scss'],
})
export class OwnerShortGuessComponent {
  private readonly service = inject(OwnerChannelsService);
  readonly check = signal<ShortGuessCheck | null>(null);
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);
  readonly dateOf = dateOf;

  wrong(e: ShortGuessError): string {
    if (e.share === null || e.low === null || e.high === null) {
      return 'no videos';
    }
    return `${e.wrong} of ${e.videos}, ${pct(e.share)} (${pct(e.low)} to ${pct(e.high)})`;
  }

  run(): void {
    this.busy.set(true);
    this.error.set(null);
    this.service.shortGuessCheck().subscribe({
      next: c => {
        this.busy.set(false);
        this.check.set(c);
      },
      // The server answers a failed check with one fixed sentence of its own (a problem's detail); nothing else shows.
      error: (e: HttpErrorResponse) => {
        this.busy.set(false);
        const detail = e.status !== 0 && typeof e.error?.detail === 'string' ? e.error.detail : null;
        this.error.set(e.status === 0 ? 'The server could not be reached.' : detail ?? SHORT_GUESS_FAILED);
      },
    });
  }
}
