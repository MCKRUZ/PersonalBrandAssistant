import { Component, computed, effect, input, output } from '@angular/core';
import { DatePipe } from '@angular/common';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { FormatOption, LabelCheckAnswer, LabelCheckItem, NONE_KEY, StoryType, StoryTypeOption, plainRule, storyTypeName } from './label-check.model';

const DROP_TEXT: Record<string, string> = {
  TitleGone: 'Its title has been deleted (titles are kept 29 days), so it can no longer be judged.',
  TitleChanged: 'The channel renamed it after the check was drawn, so you would judge a different title from the one labelled.',
  VideoDeleted: 'The video record is gone.',
};

/** One item of the blind check: what the owner can see of the video, and the two answers. Nothing here shows the
 *  LLM's label. The title is bound as text, so Angular escapes it. */
@Component({
  selector: 'app-label-check-item',
  standalone: true,
  imports: [ReactiveFormsModule, DatePipe],
  template: `
    <article class="panel item" data-testid="label-check-item">
      <div class="item-head">
        <span class="pos">Item {{ item().position }}</span>
        @if (item().answeredAt) { <span class="tag done">Answered</span> }
      </div>
      @if (item().answerable) {
        <h2 class="title" data-testid="item-title">{{ item().title }}</h2>
        <dl class="facts">
          <div><dt>Length</dt><dd>{{ duration() }}</dd></div>
          <div><dt>Likely a Short</dt><dd>{{ yesNo(item().likelyShort) }}</dd></div>
          <div><dt>Made for kids</dt><dd>{{ yesNo(item().madeForKids) }}</dd></div>
          <div><dt>YouTube category</dt><dd>{{ item().categoryId ?? 'Unknown' }}</dd></div>
          <div><dt>Title deleted on</dt><dd>{{ item().titleKeptUntil | date: 'mediumDate' }}</dd></div>
        </dl>
        <form [formGroup]="form" (ngSubmit)="submit()">
          <label>Format
            <select formControlName="formatKey" data-testid="format-select">
              <option value="" disabled>Choose a format</option>
              @for (f of sortedFormats(); track f.key) { <option [value]="f.key">{{ f.name }}</option> }
              <option [value]="noneKey">None of these</option>
            </select>
          </label>
          @if (chosenFormat(); as f) { <p class="hint">{{ f.description }}</p> }
          <label>Story type
            <select formControlName="storyType" data-testid="story-select">
              <option value="" disabled>Choose a story type</option>
              @for (s of storyTypes(); track s.type) { <option [value]="s.type">{{ storyTypeName(s.type) }}</option> }
            </select>
          </label>
          @if (chosenStory(); as s) { <p class="hint">{{ s.meaning }}</p> }
          <p class="hint rule">{{ rule() }}</p>
          <button type="submit" class="btn primary" [disabled]="form.invalid || saving()" data-testid="save-next">Save and next</button>
        </form>
      } @else {
        <p class="dropped" data-testid="item-dropped">{{ dropText() }} It is left out of the result.</p>
      }
    </article>
  `,
  styles: [`
    .panel { background: var(--surface-card); border: 1px solid var(--surface-border); border-radius: var(--r); padding: 18px 20px; }
    .item-head { display: flex; gap: 10px; align-items: center; margin-bottom: 8px; }
    .pos { font-size: 11px; letter-spacing: .05em; text-transform: uppercase; color: var(--text-secondary); }
    .tag.done { font-size: 11px; padding: 2px 8px; border-radius: var(--r-pill); background: var(--accent-soft); color: var(--brand-primary); }
    .title { font-family: var(--font-display); font-size: 21px; font-weight: 400; color: var(--text-primary); margin: 0 0 14px; overflow-wrap: anywhere; }
    .facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; margin: 0 0 18px; }
    .facts dt { font-size: 11px; color: var(--text-secondary); text-transform: uppercase; letter-spacing: .04em; }
    .facts dd { margin: 2px 0 0; color: var(--text-primary); font-family: var(--font-mono); font-size: 13px; }
    form { display: flex; flex-direction: column; gap: 8px; max-width: 560px; }
    label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--text-secondary); }
    select { background: var(--surface-elevated); color: var(--text-primary); border: 1px solid var(--surface-border); border-radius: var(--r-control); padding: 8px 10px; font-size: 14px; }
    .hint { margin: 0 0 6px; font-size: 12px; color: var(--text-secondary); }
    .rule { font-style: italic; }
    .btn { align-self: flex-start; margin-top: 6px; padding: 8px 16px; border-radius: var(--r-control); border: 1px solid var(--surface-border); cursor: pointer; }
    .btn.primary { background: var(--brand-primary); color: var(--text-on-brand, #fff); border-color: transparent; }
    .btn:disabled { opacity: .5; cursor: not-allowed; }
    .dropped { color: var(--text-secondary); margin: 0; }
  `],
})
export class LabelCheckItemComponent {
  readonly item = input.required<LabelCheckItem>();
  readonly formats = input.required<FormatOption[]>();
  readonly storyTypes = input.required<StoryTypeOption[]>();
  readonly precedenceRule = input('');
  readonly saving = input(false);
  readonly save = output<LabelCheckAnswer>();

  readonly noneKey = NONE_KEY;
  readonly storyTypeName = storyTypeName;
  readonly form = new FormGroup({
    formatKey: new FormControl('', { nonNullable: true, validators: Validators.required }),
    storyType: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });
  private readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });

  readonly duration = computed(() => {
    const s = this.item().durationSeconds;
    return s === null ? 'Unknown' : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  });
  readonly sortedFormats = computed(() => [...this.formats()].sort((a, b) => a.name.localeCompare(b.name)));
  readonly rule = computed(() => plainRule(this.precedenceRule()));
  readonly dropText = computed(() => DROP_TEXT[this.item().dropReason ?? ''] ?? 'It can no longer be answered.');
  readonly chosenFormat = computed(() => this.formats().find(f => f.key === this.value().formatKey));
  readonly chosenStory = computed(() => this.storyTypes().find(s => s.type === this.value().storyType));

  constructor() {
    // A new item resets the form to that item's saved answer, if it has one.
    effect(() => {
      const item = this.item();
      this.form.reset({ formatKey: item.ownerFormatKey ?? '', storyType: item.ownerStoryType ?? '' });
    });
  }

  yesNo(value: boolean | null): string {
    return value === null ? 'Unknown' : value ? 'Yes' : 'No';
  }

  submit(): void {
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    this.save.emit({ formatKey: v.formatKey, storyType: v.storyType as StoryType });
  }
}
