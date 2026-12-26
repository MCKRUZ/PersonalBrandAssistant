import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { LabelCheckService } from './label-check.service';
import { LabelCheckAnswer, LabelCheckItems, LabelCheckResult, LabelCheckSample } from './label-check.model';
import { LabelCheckItemComponent } from './label-check-item.component';
import { GATE_TEXT, LabelCheckResultComponent } from './label-check-result.component';

export const FIXTURE_BANNER = 'Synthetic data: this check proves the workflow, not the labels.';

/** The owner's blind hand-check of the labeller: start or resume a check, answer one item at a time, close it
 *  once every answerable item is answered, then read the frozen result. */
@Component({
  selector: 'app-label-check',
  standalone: true,
  imports: [DatePipe, LabelCheckItemComponent, LabelCheckResultComponent],
  template: `
    <div class="page">
      <header class="page-head">
        <div>
          <h1 class="page-title">Label hand-check</h1>
          <p class="page-sub">Answer each video yourself. The labeller's answers stay hidden until you close the check.</p>
        </div>
        @if (!check()) {
          <button class="btn primary" (click)="start()" [disabled]="busy()" data-testid="start">{{ hasOpen() ? 'Resume check' : 'Start a check' }}</button>
        }
      </header>
      @if (error()) { <p class="error" role="alert" data-testid="error">{{ error() }}</p> }

      @if (check(); as c) {
        @if (c.isFixture) { <p class="banner" data-testid="fixture-banner">{{ fixtureBanner }}</p> }
        <div class="bar">
          <span data-testid="progress">{{ c.answered }} of {{ c.size }} answered, {{ c.stillToAnswer }} still to answer</span>
          <span class="spacer"></span>
          <button class="btn" (click)="back()">All checks</button>
          @if (!c.isClosed) {
            <button class="btn" (click)="move(-1)" [disabled]="index() === 0">Previous</button>
            <button class="btn" (click)="move(1)" [disabled]="index() >= c.items.length - 1">Next</button>
            <button class="btn primary" (click)="close()" [disabled]="!canClose() || busy()" data-testid="close">Close check</button>
          }
        </div>
        @if (!c.isClosed && current(); as item) {
          <app-label-check-item [item]="item" [formats]="c.formats" [storyTypes]="c.storyTypes"
            [precedenceRule]="c.precedenceRule" [saving]="busy()" (save)="save($event)" />
        }
        @if (result(); as r) { <app-label-check-result [result]="r" [formats]="c.formats" /> }
      } @else {
        <section class="panel">
          <div class="panel-head"><h2>Checks</h2></div>
          @if (samples().length) {
            <table class="data-table">
              <thead><tr><th>Drawn</th><th>Version</th><th>Answered</th><th>Outcome</th><th></th></tr></thead>
              <tbody>
                @for (s of samples(); track s.id) {
                  <tr>
                    <td>{{ s.createdAt | date: 'medium' }}</td>
                    <td>{{ s.labellerVersion }}{{ s.source === 'Fixture' ? ' (synthetic)' : '' }}</td>
                    <td class="num">{{ s.answered }} / {{ s.drawnSize }}</td>
                    <td>{{ s.closedAt ? gateText(s) : 'Open' }}</td>
                    <td><button class="btn" (click)="open(s.id)">{{ s.closedAt ? 'View' : 'Continue' }}</button></td>
                  </tr>
                }
              </tbody>
            </table>
          } @else { <p class="note">No checks yet.</p> }
        </section>
      }
    </div>
  `,
  styles: [`
    .page { padding: 28px; display: flex; flex-direction: column; gap: 16px; max-width: 1100px; }
    .page-head { display: flex; align-items: flex-end; justify-content: space-between; gap: 16px; flex-wrap: wrap; }
    .page-title { font-family: var(--font-display); font-size: 28px; line-height: 1.1; color: var(--text-primary); margin: 0; }
    .page-sub, .note { margin: 6px 0 0; color: var(--text-secondary); font-size: 13px; }
    .banner { margin: 0; padding: 10px 14px; border-radius: var(--r-control); background: color-mix(in srgb, #f0b35f 16%, transparent); color: #f0b35f; font-size: 13px; }
    .error { margin: 0; padding: 10px 14px; border-radius: var(--r-control); background: color-mix(in srgb, #f0935f 16%, transparent); color: #f0935f; font-size: 13px; }
    .bar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: 13px; color: var(--text-secondary); }
    .spacer { flex: 1; }
    .btn { padding: 7px 14px; border-radius: var(--r-control); border: 1px solid var(--surface-border); background: var(--surface-elevated); color: var(--text-primary); cursor: pointer; font-size: 13px; }
    .btn.primary { background: var(--brand-primary); color: var(--text-on-brand, #fff); border-color: transparent; }
    .btn:disabled { opacity: .5; cursor: not-allowed; }
    .panel { background: var(--surface-card); border: 1px solid var(--surface-border); border-radius: var(--r); padding: 18px 20px; }
    .panel-head h2 { font-family: var(--font-display); font-size: 17px; font-weight: 400; color: var(--text-primary); margin: 0 0 12px; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 13px; }
    .data-table th { text-align: left; font-weight: 500; color: var(--text-secondary); font-size: 11px; text-transform: uppercase; padding: 8px 12px; border-bottom: 1px solid var(--surface-border); }
    .data-table td { padding: 9px 12px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 55%, transparent); color: var(--text-primary); }
    .num { font-family: var(--font-mono); }
  `],
})
export class LabelCheckComponent implements OnInit {
  private readonly service = inject(LabelCheckService);
  readonly fixtureBanner = FIXTURE_BANNER;
  readonly samples = signal<LabelCheckSample[]>([]);
  readonly check = signal<LabelCheckItems | null>(null);
  readonly result = signal<LabelCheckResult | null>(null);
  readonly index = signal(0);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  readonly hasOpen = computed(() => this.samples().some(s => !s.closedAt));
  readonly current = computed(() => this.check()?.items[this.index()] ?? null);
  readonly canClose = computed(() => { const c = this.check(); return !!c && !c.isClosed && c.stillToAnswer === 0; });

  ngOnInit(): void {
    this.loadSamples();
  }

  gateText(s: LabelCheckSample): string {
    return s.gate ? GATE_TEXT[s.gate] : 'Closed';
  }

  start(): void {
    this.run(this.service.start(), s => this.open(s.id));
  }

  open(id: string): void {
    this.result.set(null);
    this.run(this.service.items(id), c => {
      this.check.set(c);
      this.index.set(this.nextToAnswer(c, 0));
      if (c.isClosed) this.loadResult(id);
    });
  }

  save(answer: LabelCheckAnswer): void {
    const c = this.check();
    const item = this.current();
    if (!c || !item) return;
    this.run(this.service.answer(c.sampleId, item.position, answer), () => this.reload(c.sampleId, this.index() + 1),
      () => this.reload(c.sampleId, this.index()));
  }

  move(step: number): void {
    const c = this.check();
    if (!c) return;
    this.index.set(Math.min(Math.max(this.index() + step, 0), c.items.length - 1));
  }

  close(): void {
    const c = this.check();
    if (!c) return;
    this.run(this.service.close(c.sampleId), () => { this.loadSamples(); this.open(c.sampleId); });
  }

  back(): void {
    this.check.set(null);
    this.result.set(null);
    this.error.set(null);
    this.loadSamples();
  }

  private reload(id: string, from: number): void {
    this.service.items(id).subscribe({
      next: c => { this.check.set(c); this.index.set(this.nextToAnswer(c, from)); },
      error: e => this.error.set(messageOf(e)),
    });
  }

  /** The first item at or after `from` that still needs an answer, wrapping round; else `from`, kept in range. */
  private nextToAnswer(c: LabelCheckItems, from: number): number {
    const n = c.items.length;
    for (let k = 0; k < n; k++) {
      const i = (from + k) % n;
      if (c.items[i].answerable && !c.items[i].answeredAt) return i;
    }
    return Math.min(Math.max(from, 0), Math.max(n - 1, 0));
  }

  private loadSamples(): void {
    this.service.list().subscribe({ next: s => this.samples.set(s), error: e => this.error.set(messageOf(e)) });
  }

  private loadResult(id: string): void {
    this.service.result(id).subscribe({ next: r => this.result.set(r), error: e => this.error.set(messageOf(e)) });
  }

  private run<T>(call: Observable<T>, next: (value: T) => void, onError?: () => void): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({
      next: v => { this.busy.set(false); next(v); },
      error: e => { this.busy.set(false); this.error.set(messageOf(e)); onError?.(); },
    });
  }
}

/** The server's own reason: a string for 404 and 409, a list of messages for 400. */
function messageOf(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (typeof e.error === 'string' && e.error) return e.error;
    if (Array.isArray(e.error) && e.error.length) return e.error.join(' ');
  }
  return 'Something went wrong. Try again.';
}
