import { Component, computed, input } from '@angular/core';
import { PercentPipe } from '@angular/common';
import { Disagreement, FormatOption, LabelCheckGate, LabelCheckResult, NONE_KEY, storyTypeName } from './label-check.model';

export const GATE_TEXT: Record<LabelCheckGate, string> = {
  NotOnRealData: 'No verdict: this check ran on synthetic data.',
  InsufficientAnswers: 'No verdict: fewer than 80% of the requested items were answered. Draw a new check.',
  Passed: 'Passed: both the format and the story type agree at least 85% of the time.',
  Failed: 'Failed: at least one field agrees less than 85% of the time. Fix the labels before modelling.',
};

/** A closed check's frozen result: each field's agreement with its range, what was left out and why, the gate,
 *  and every item where the LLM and the owner differ. */
@Component({
  selector: 'app-label-check-result',
  standalone: true,
  imports: [PercentPipe],
  template: `
    @let r = result();
    <section class="panel" data-testid="label-check-result">
      <div class="panel-head"><h2>Result</h2></div>
      @if (r.gate) { <p class="gate" [class]="'gate ' + r.gate" data-testid="gate">{{ gateText() }}</p> }
      <div class="kpi-grid">
        @for (f of fields(); track f.name) {
          <div class="kpi-card">
            <span class="kpi-label">{{ f.name }} agreement</span>
            @if (f.a; as a) {
              <span class="kpi-value">{{ a.rate | percent: '1.0-1' }}</span>
              <span class="kpi-sub">{{ a.agreements }} of {{ a.answered }}; range {{ a.low | percent: '1.0-1' }} to {{ a.high | percent: '1.0-1' }}</span>
            } @else { <span class="kpi-value">None answered</span> }
          </div>
        }
        <div class="kpi-card">
          <span class="kpi-label">Both agree</span>
          <span class="kpi-value">{{ r.bothAgreements ?? 0 }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">Left out</span>
          <span class="kpi-value">{{ r.excluded ?? 0 }}</span>
          <span class="kpi-sub">{{ droppedText() }}</span>
        </div>
      </div>
      <p class="note">{{ r.rangeNote }}</p>
      @if (r.disagreements.length) {
        <table class="data-table">
          <thead><tr><th>Item</th><th>Title</th><th>LLM said</th><th>You said</th></tr></thead>
          <tbody>
            @for (d of r.disagreements; track d.position) {
              <tr>
                <td class="num">{{ d.position }}</td>
                <td>{{ d.title ?? '(title deleted)' }}</td>
                <td>{{ d.llmFailed ? 'Gave no usable answer' : llmSaid(d) }}</td>
                <td>{{ formatName(d.ownerFormatKey) }}, {{ storyTypeName(d.ownerStoryType) }}</td>
              </tr>
            }
          </tbody>
        </table>
      } @else { <p class="note">No disagreements.</p> }
    </section>
  `,
  styles: [`
    .panel { background: var(--surface-card); border: 1px solid var(--surface-border); border-radius: var(--r); padding: 18px 20px; }
    .panel-head h2 { font-family: var(--font-display); font-size: 17px; font-weight: 400; color: var(--text-primary); margin: 0 0 12px; }
    .gate { margin: 0 0 14px; padding: 10px 12px; border-radius: var(--r-control); background: var(--surface-elevated); color: var(--text-primary); }
    .gate.Passed { border-left: 3px solid var(--status-approved, #4ade80); }
    .gate.Failed { border-left: 3px solid var(--status-rejected, #f0935f); }
    .kpi-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(168px, 1fr)); gap: 14px; margin-bottom: 12px; }
    .kpi-card { background: var(--surface-elevated); border: 1px solid var(--surface-border); border-radius: var(--r); padding: 14px 16px; display: flex; flex-direction: column; gap: 6px; }
    .kpi-label { font-size: 11px; letter-spacing: .05em; text-transform: uppercase; color: var(--text-secondary); }
    .kpi-value { font-family: var(--font-mono); font-size: 24px; font-weight: 600; color: var(--text-primary); }
    .kpi-sub, .note { font-size: 12px; color: var(--text-secondary); margin: 0; }
    .note { margin: 0 0 12px; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 13px; }
    .data-table th { text-align: left; font-weight: 500; color: var(--text-secondary); font-size: 11px; text-transform: uppercase; padding: 8px 12px; border-bottom: 1px solid var(--surface-border); }
    .data-table td { padding: 9px 12px; border-bottom: 1px solid color-mix(in srgb, var(--surface-border) 55%, transparent); color: var(--text-primary); overflow-wrap: anywhere; }
    .num { font-family: var(--font-mono); }
  `],
})
export class LabelCheckResultComponent {
  readonly result = input.required<LabelCheckResult>();
  readonly formats = input<FormatOption[]>([]);
  readonly storyTypeName = storyTypeName;

  readonly fields = computed(() => [
    { name: 'Format', a: this.result().format },
    { name: 'Story type', a: this.result().story },
  ]);
  readonly gateText = computed(() => { const g = this.result().gate; return g ? GATE_TEXT[g] : ''; });
  formatName(key: string): string {
    return key === NONE_KEY ? 'None of these' : this.formats().find(f => f.key === key)?.name ?? key;
  }

  llmSaid(d: Disagreement): string {
    return `${this.formatName(d.llmFormatKey)}, ${storyTypeName(d.llmStoryType)}`;
  }

  readonly droppedText = computed(() => {
    const parts = Object.entries(this.result().droppedByReason).map(([reason, n]) => `${n} ${REASON[reason] ?? reason}`);
    return parts.length ? parts.join(', ') : 'Nothing left out';
  });
}

const REASON: Record<string, string> = { TitleGone: 'title deleted', TitleChanged: 'renamed', VideoDeleted: 'video gone' };
