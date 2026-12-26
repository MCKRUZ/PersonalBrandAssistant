import { Component, computed, inject, input, output, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { pct, views } from '../results/results-format';
import { dateOf } from '../models/models-format';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannel, OwnerNote, OwnerPrediction, OwnerPredictionKind } from './owner.model';
import { KIND_TEXT, brierText, chanceRange, find, levelsOf, refusalsOf } from './owner-format';

/** The server's cap on a note (OwnerChannelNote.MaxLength); the server checks it again. */
export const NOTE_MAX = 500;
export const NOTE_FAILED = 'The note could not be saved.';
export const NO_MODEL_A = 'Model A wasn\'t in use when this channel was registered, so no Model A figure was locked.';

/** Every figure locked for one channel, each with its score once settled, and the channel's dated notes. Nothing
 *  here edits a prediction: a note is the only thing that can be added. */
@Component({
  selector: 'app-owner-channel-detail',
  standalone: true,
  imports: [FormsModule],
  template: `
    <div class="scroll">
      <table data-testid="owner-locked">
        <tr><th>Chance of reaching</th>@for (l of levels(); track l) { <th class="num">{{ views(l) }} views</th> }</tr>
        @for (k of kinds(); track k) {
          <tr [attr.data-testid]="'owner-locked-' + k">
            <td>{{ kindText[k] }}</td>
            @for (l of levels(); track l) {
              @if (find(channel(), k, l); as p) {
                <td class="num">{{ pct(p.probability) }} <span class="range">{{ chanceRange(p) }} </span>
                  <br><span class="sub" data-testid="owner-sample">{{ sample(p) }}</span>
                  @if (p.score; as s) {
                    <br><span class="sub">@if (s.brier !== null) { Brier {{ brierText(s.brier) }} } @else { worst case {{ brierText(s.worstCaseBrier) }} }</span>
                  }
                </td>
              } @else { <td class="num sub">none</td> }
            }
          </tr>
        }
      </table>
    </div>
    @if (!hasModelA()) { <p class="sub" data-testid="owner-no-model-a">{{ noModelA }}</p> }
    <p class="sub">Registered {{ dateOf(channel().registeredAt) }}. Channel ID {{ channel().channelId }}.</p>
    @for (n of channel().channelNotes; track n.id) {
      <p class="sub" data-testid="owner-note">{{ dateOf(n.writtenAt) }}: {{ n.text }}</p>
    }
    <form class="note-form" (ngSubmit)="addNote()">
      <input name="note" [(ngModel)]="draft" [maxlength]="noteMax" placeholder="Add a dated note, such as a change of narrator"
        aria-label="Note" data-testid="owner-note-input" />
      <button type="submit" class="btn quiet" data-testid="owner-note-button" [disabled]="busy() || !draft.trim()">Add a note</button>
    </form>
    @for (r of refusals(); track r) { <p class="error" role="alert" data-testid="owner-note-error">{{ r }}</p> }`,
  styleUrls: ['../models/models.scss', './owner.scss'],
})
export class OwnerChannelDetailComponent {
  private readonly service = inject(OwnerChannelsService);
  readonly channel = input.required<OwnerChannel>();
  readonly noteAdded = output<OwnerNote>();
  readonly busy = signal(false);
  readonly refusals = signal<string[]>([]);
  readonly noteMax = NOTE_MAX;
  readonly noModelA = NO_MODEL_A;
  readonly kindText = KIND_TEXT;
  readonly pct = pct;
  readonly views = views;
  readonly dateOf = dateOf;
  readonly brierText = brierText;
  readonly chanceRange = chanceRange;
  readonly find = find;
  draft = '';

  readonly levels = computed(() => levelsOf(this.channel()));
  readonly hasModelA = computed(() => this.channel().predictions.some(p => p.kind === 'A'));
  readonly kinds = computed<OwnerPredictionKind[]>(() => this.hasModelA() ? ['A', 'B1', 'B0'] : ['B1', 'B0']);

  /** The finished channels this level's figure rests on; Model A gives the channels it was trained on. */
  sample(p: OwnerPrediction): string {
    const n = p.channels.toLocaleString('en-US');
    return p.successes === null ? `from ${n} channels` : `${p.successes.toLocaleString('en-US')} of ${n} reached it`;
  }

  addNote(): void {
    const text = this.draft.trim();
    if (!text || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.refusals.set([]);
    this.service.addNote(this.channel().id, text).subscribe({
      next: note => {
        this.busy.set(false);
        this.draft = '';
        this.noteAdded.emit(note);
      },
      error: (e: HttpErrorResponse) => {
        this.busy.set(false);
        this.refusals.set(refusalsOf(e, NOTE_FAILED));
      },
    });
  }
}
