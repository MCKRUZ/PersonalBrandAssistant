import { Component, computed, input } from '@angular/core';
import { OwnerTable } from './models.model';
import { views } from '../results/results-format';
import { chanceText } from './models-format';

/** "Should I start this?": the frozen Model A's chance for a brand-new channel in each format, posting long videos or
 *  Shorts, with a 90% range from refits. AI feasibility and work per video sit beside it, never blended in (plan 6). */
@Component({
  selector: 'app-models-owner',
  standalone: true,
  template: `
    <p class="sub">For a brand-new channel as the cohort first sees one (1 upload, 0 days old): the chance its typical
      video passes {{ views(level()) }} views by day 14, with a 90% range from {{ owner().refits }} refits. Highest chance
      for long videos first.</p>
    <div class="scroll"><table data-testid="owner">
      <thead><tr><th>Format</th><th class="num">Posting long videos</th><th class="num">Posting Shorts</th>
        <th class="num">Trained on</th><th class="num">AI feasibility</th><th class="num">Work per video</th></tr></thead>
      <tbody>
        @for (r of rows(); track r.formatId) {
          <tr><td>{{ r.name }}</td>
            <td class="num"><strong>{{ pct(r.long.estimate) }}</strong><div class="range">{{ pct(r.long.low) }} to {{ pct(r.long.high) }}</div></td>
            <td class="num"><strong>{{ pct(r.shorts.estimate) }}</strong><div class="range">{{ pct(r.shorts.low) }} to {{ pct(r.shorts.high) }}</div></td>
            <td class="num">{{ r.trainingChannels }}</td><td class="num">{{ r.aiFeasibility }} / 5</td><td class="num">{{ r.workPerVideo }} / 5</td></tr>
        }
      </tbody>
    </table></div>
    <p [class.neg]="owner().extrapolation" data-testid="owner-note">{{ owner().note }}</p>
    <p class="sub">The model learned posting pace from before enrolment, so it can't say what a planned pace would do.
      AI feasibility and work per video are the format ratings, shown beside the chance and never blended into it.</p>
    <p class="ours">Our derived figures, from the frozen Model A.</p>
  `,
  styleUrl: './models.scss',
})
export class ModelsOwnerComponent {
  readonly owner = input.required<OwnerTable>();
  readonly level = input.required<number>();
  readonly pct = chanceText;
  readonly views = views;

  readonly rows = computed(() =>
    [...this.owner().rows].sort((a, b) => b.long.estimate - a.long.estimate || a.name.localeCompare(b.name)));
}
