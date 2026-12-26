import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { FormatRow } from '../results/results.model';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannel, OwnerPlannedLength } from './owner.model';
import { refusalsOf } from './owner-format';

export const REGISTER_FAILED = 'The channel could not be registered.';
export const WHY_REFUSED = [
  'It has already posted a video. Odds given after the first video can\'t be scored honestly.',
  'It is one of the study\'s channels, or it is already registered.',
  'No channel in the chosen format has finished at a level yet, so there are no odds to lock.',
  'It is a real channel and YouTube hasn\'t approved the app\'s use of its data yet.',
];

/** Registers one of the owner's channels before its first video; the server locks the odds in the same save. The
 *  shape check here only saves a round trip: the server checks everything again. */
@Component({
  selector: 'app-owner-register',
  standalone: true,
  imports: [ReactiveFormsModule],
  template: `
    <section class="panel" data-testid="owner-register">
      <h2>Register a channel</h2>
      <p class="sub">Before its first video. The odds are locked the moment you press Register.</p>
      <form [formGroup]="form" (ngSubmit)="submit()" class="form">
        <label>Channel ID
          <input formControlName="channelId" data-testid="owner-channel-id" autocomplete="off"
            [placeholder]="synthetic() ? 'FIXTURE_… (synthetic data)' : 'UC… from YouTube Studio'" />
        </label>
        @if (idInvalid()) {
          <p class="field-error" data-testid="owner-id-error">Use the channel ID from YouTube Studio: letters, digits, - and _ only.</p>
        }
        <label>Format
          <select formControlName="formatId" data-testid="owner-format">
            @for (f of formats(); track f.formatId) { <option [value]="f.formatId">{{ f.name }}</option> }
          </select>
        </label>
        @if (!formats().length) {
          <p class="field-error" data-testid="owner-no-formats">No format is active yet, so there is nothing to register a channel against.</p>
        }
        <div class="field">Planned length
          <div class="pickers" role="group" aria-label="Planned length">
            @for (l of lengths; track l.value) {
              <button type="button" [attr.aria-pressed]="form.controls.plannedLength.value === l.value"
                [attr.data-testid]="'owner-length-' + l.value" (click)="form.controls.plannedLength.setValue(l.value)">{{ l.text }}</button>
            }
          </div>
        </div>
        <p class="note" data-testid="owner-register-note">{{ registerNote() }}</p>
        @for (r of refusals(); track r) { <p class="error" role="alert" data-testid="owner-refusal">{{ r }}</p> }
        <button type="submit" class="btn primary" data-testid="owner-register-button" [disabled]="busy() || form.invalid">
          {{ busy() ? 'Locking the odds…' : 'Register and lock the odds' }}
        </button>
      </form>
      <details data-testid="owner-why-refused">
        <summary>Why registration can be refused</summary>
        <div class="body"><ul class="plain">@for (w of whyRefused; track w) { <li>{{ w }}</li> }</ul></div>
      </details>
    </section>`,
  styleUrls: ['../models/models.scss', './owner.scss'],
})
export class OwnerRegisterComponent implements OnInit {
  private readonly service = inject(OwnerChannelsService);
  private readonly fb = inject(FormBuilder);
  readonly formats = input.required<FormatRow[]>();
  readonly registerNote = input.required<string>();
  readonly synthetic = input.required<boolean>();
  readonly registered = output<OwnerChannel>();
  readonly busy = signal(false);
  readonly refusals = signal<string[]>([]);
  readonly whyRefused = WHY_REFUSED;
  readonly lengths: { value: OwnerPlannedLength; text: string }[] = [
    { value: 'Long', text: 'Long videos' }, { value: 'Shorts', text: 'Shorts' }];

  readonly form = this.fb.nonNullable.group({
    channelId: ['', [Validators.required, Validators.maxLength(64), Validators.pattern(/^\s*[A-Za-z0-9_-]+\s*$/)]],
    formatId: ['', Validators.required],
    plannedLength: ['Long' as OwnerPlannedLength, Validators.required],
  });

  private readonly touchedId = signal(false);
  // The control's status as a signal, so the message follows every edit and not just the first.
  private readonly idStatus = toSignal(this.form.controls.channelId.statusChanges,
    { initialValue: this.form.controls.channelId.status });
  readonly idInvalid = computed(() => this.touchedId() && this.idStatus() === 'INVALID');

  constructor() {
    this.form.controls.channelId.valueChanges.subscribe(() => this.touchedId.set(true));
  }

  ngOnInit(): void {
    const first = this.formats()[0];
    if (first && !this.form.controls.formatId.value) {
      this.form.controls.formatId.setValue(first.formatId);
    }
  }

  submit(): void {
    if (this.form.invalid || this.busy()) {
      return;
    }
    const value = this.form.getRawValue();
    this.busy.set(true);
    this.refusals.set([]);
    this.service.register({ ...value, channelId: value.channelId.trim() }).subscribe({
      next: channel => {
        this.busy.set(false);
        this.form.controls.channelId.reset('');
        this.touchedId.set(false);
        this.registered.emit(channel);
      },
      error: (e: HttpErrorResponse) => {
        this.busy.set(false);
        this.refusals.set(refusalsOf(e, REGISTER_FAILED));
      },
    });
  }
}
