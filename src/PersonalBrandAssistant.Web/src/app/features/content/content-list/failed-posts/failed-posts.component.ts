import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ContentStore } from '../../stores/content.store';
import { PLATFORM_META } from '../../models/platform-metadata';
import { PlatformDotComponent } from '../../shared/platform-dot.component';

/**
 * The posts that failed and are waiting for a person, with the reason and Retry. It sits above the board
 * because the column a failed clip stays in can be scrolled out of sight.
 */
@Component({
  selector: 'app-failed-posts',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, PlatformDotComponent],
  template: `
    @if (store.failuresUnknown()) {
      <section class="strip" data-testid="failures-unknown">
        <h2>PBA could not check for failed posts</h2>
        <p class="why alone">A post may have failed without showing here. Reload the page to check again.</p>
      </section>
    }
    @if (store.failures().length > 0) {
      <section class="strip" data-testid="failed-posts" aria-labelledby="failed-posts-title">
        <h2 id="failed-posts-title">{{ heading() }}</h2>
        <ul>
          @for (f of store.failures(); track f.contentId + f.publish.platform) {
            <li data-testid="failed-post">
              <app-platform-dot [platform]="f.publish.platform" variant="tile" />
              <div class="what">
                <strong>{{ f.title }}</strong>
                <p class="why">
                  @switch (f.progress?.state) {
                    @case ('publishing') { {{ f.progress?.message }} }
                    @case ('published') { {{ f.progress?.message ?? 'Posted to ' + label(f.publish.platform) + ' just now.' }} }
                    @case ('waiting') { {{ f.progress?.message }} }
                    @case ('unconfirmed') { {{ f.progress?.message }} }
                    @default {
                      <em>Failed on {{ label(f.publish.platform) }}{{ f.progress ? '' : (f.publish.publishedAt | date: ', EEE MMM d, h:mm a') }}.</em>
                      {{ f.progress ? f.progress.message : f.publish.errorMessage }}
                      Check {{ label(f.publish.platform) }} before you retry, in case it posted anyway.
                    }
                  }
                </p>
              </div>
              <div class="act" aria-live="polite">
                @switch (f.progress?.state) {
                  @case ('publishing') { <span class="spinner"></span> Publishing… }
                  @case ('published') {
                    <span class="ok">✓ Published</span>
                    @if (f.progress?.url; as url) { <a [href]="url" target="_blank" rel="noopener">View ↗</a> }
                  }
                  @case ('waiting') { <span class="wait">◴ Still scheduled</span> }
                  @case ('unconfirmed') { <span class="fail">Not confirmed</span> }
                  @default {
                    <button type="button" class="retry" data-testid="retry-failed"
                      [attr.aria-label]="'Retry ' + f.title + ' on ' + label(f.publish.platform)"
                      (click)="store.retryFailure(f)">Retry</button>
                  }
                }
              </div>
            </li>
          }
        </ul>
      </section>
    }
  `,
  styles: [`
    :host { display: block; flex-shrink: 0; padding: 0 28px; }
    :host:empty { display: none; }
    .strip {
      max-height: 38vh; overflow-y: auto; margin-bottom: 16px;
      border: 1px solid color-mix(in srgb, var(--voice-low) 35%, transparent); border-radius: var(--r);
      background: color-mix(in srgb, var(--voice-low) 7%, var(--surface-base));
    }
    h2 { margin: 0; padding: 12px 16px 4px; font-size: 14px; font-weight: 600; color: var(--text-primary); }
    ul { list-style: none; margin: 0; padding: 0; }
    li { display: flex; align-items: center; gap: 14px; padding: 12px 16px; }
    li + li { border-top: 1px solid color-mix(in srgb, var(--voice-low) 18%, transparent); }
    .what { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .what strong { font-size: 14px; font-weight: 600; color: var(--text-primary); }
    .why { margin: 2px 0 0; font-size: 13px; color: var(--text-secondary); }
    .why.alone { padding: 0 16px 12px; }
    .why em { font-style: normal; font-weight: 600; color: var(--voice-low); }
    .act { display: flex; align-items: center; gap: 8px; flex-shrink: 0; font-size: 13px; color: var(--text-secondary); }
    .ok { color: var(--status-published); font-weight: 600; }
    .wait { color: var(--status-scheduled); font-weight: 600; }
    .fail { color: var(--voice-low); font-weight: 600; }
    a { color: var(--brand-primary); }
    .retry {
      padding: 7px 16px; font: inherit; font-weight: 600; cursor: pointer; background: transparent;
      color: var(--brand-primary-hover); border: 1px solid var(--brand-primary); border-radius: var(--r-control);
    }
    .retry:hover { background: var(--accent-soft); }
    .spinner {
      width: 12px; height: 12px; border-radius: 50%;
      border: 2px solid var(--surface-border); border-top-color: var(--brand-primary);
      animation: spin 0.7s linear infinite;
    }
    @keyframes spin { to { transform: rotate(360deg); } }
    @media (max-width: 640px) {
      .strip { max-height: none; }
      li { flex-wrap: wrap; }
      .act { width: 100%; padding-left: 44px; }
    }
  `],
})
export class FailedPostsComponent {
  readonly store = inject(ContentStore);

  readonly heading = computed(() => {
    const n = this.store.failedOn().size;
    if (n === 0) return 'Nothing is waiting for you';
    return n === 1 ? '1 post did not go out' : `${n} posts did not go out`;
  });

  label(platform: keyof typeof PLATFORM_META): string {
    return PLATFORM_META[platform].label;
  }
}
