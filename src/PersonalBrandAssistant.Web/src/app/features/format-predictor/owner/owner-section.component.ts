import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { pct, views } from '../results/results-format';
import { dateOf } from '../models/models-format';
import { FormatRow } from '../results/results.model';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannel, OwnerChannels, OwnerNote, OwnerPredictionKind } from './owner.model';
import { KIND_TEXT, brierText, chanceRange, endingAt, find, levelsOf, standsOf } from './owner-format';
import { OwnerRegisterComponent } from './owner-register.component';
import { OwnerChannelDetailComponent } from './owner-channel-detail.component';
import { OwnerShortGuessComponent } from './owner-short-guess.component';

export const OWNER_FIXTURE_BANNER = 'Synthetic data: these channels prove the method, not your channels.';
export const NO_CHANNELS = 'No channel registered yet. Register one before its first video and its odds are locked here.';

const STEP_TEXT: Record<string, string> = {
  OwnerTracking: 'Owner tracking',
  OwnerExistenceSweep: 'Owner existence sweep',
  OwnerScoring: 'Owner scoring',
};

/** "Your channels" (slice 8, layout A): the registration form beside a table of the owner's channels, each with the
 *  odds locked at registration and, after its window, how it ended. It loads on its own, so a failure here leaves
 *  the rest of the results page standing. */
@Component({
  selector: 'app-results-owner',
  standalone: true,
  imports: [OwnerRegisterComponent, OwnerChannelDetailComponent, OwnerShortGuessComponent],
  templateUrl: './owner-section.component.html',
  styleUrls: ['../models/models.scss', './owner.scss'],
})
export class ResultsOwnerComponent implements OnInit {
  private readonly service = inject(OwnerChannelsService);
  readonly formats = input.required<FormatRow[]>();
  readonly owner = signal<OwnerChannels | null>(null);
  readonly error = signal<string | null>(null);
  readonly fixtureBanner = OWNER_FIXTURE_BANNER;
  readonly noChannels = NO_CHANNELS;
  readonly kindText = KIND_TEXT;
  readonly pct = pct;
  readonly views = views;
  readonly dateOf = dateOf;
  readonly brierText = brierText;
  readonly chanceRange = chanceRange;
  readonly find = find;
  readonly standsOf = standsOf;

  readonly activeFormats = computed(() => this.formats().filter(f => f.isActive));
  readonly headline = computed(() => this.owner()?.headlineLevel ?? 0);
  readonly healthPeek = computed(() => {
    const steps = this.owner()?.steps ?? [];
    return steps.length ? steps.map(s => `${this.stepText(s.step)}: ${s.ending}`).join(', ') : 'not run yet';
  });

  ngOnInit(): void {
    this.service.get().subscribe({
      next: o => this.owner.set(o),
      error: (e: HttpErrorResponse) =>
        this.error.set(e.status === 0 ? 'The server could not be reached, so Your channels is missing.'
          : 'Your channels could not be loaded.'),
    });
  }

  stepText(step: string): string {
    return STEP_TEXT[step] ?? step;
  }

  kindName(kind: OwnerPredictionKind): string {
    return this.kindText[kind];
  }

  noteCount(c: OwnerChannel): string {
    const n = c.channelNotes.length;
    return n === 0 ? '' : n === 1 ? '1 note' : `${n} notes`;
  }

  /** "Day 23 of 60, 4 videos" while it runs, counting to the window locked at registration. */
  progress(c: OwnerChannel): string {
    if (c.status === 'Vanished') {
      return 'Channel deleted, waiting for its result';
    }
    const videos = c.videoDays.length === 1 ? '1 video' : `${c.videoDays.length} videos`;
    return `Day ${Math.min(c.dayCount, c.observationDays)} of ${c.observationDays}, ${videos}`;
  }

  scored(c: OwnerChannel): boolean {
    return levelsOf(c).some(l => endingAt(c, l) !== null);
  }

  onRegistered(channel: OwnerChannel): void {
    this.owner.update(o => o && { ...o, channels: [...o.channels, channel] });
  }

  onNoteAdded(channelRowId: string, note: OwnerNote): void {
    this.owner.update(o => o && {
      ...o,
      channels: o.channels.map(c => c.id === channelRowId ? { ...c, channelNotes: [...c.channelNotes, note] } : c),
    });
  }
}
