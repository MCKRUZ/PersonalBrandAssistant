import {
  Component,
  DestroyRef,
  HostListener,
  OnDestroy,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { A11yModule } from '@angular/cdk/a11y';
import { Platform } from '../../models/content.model';
import type { ContentDetail, PlatformConnectionStatus } from '../../models/content.model';
import { Observable, Subscription } from 'rxjs';
import { PublishProgress, PublishProgressService } from '../../services/publish-progress.service';
import { PLATFORM_META, PUBLISHABLE_PLATFORMS, deliveryBadge } from '../../models/platform-metadata';
import { PlatformDotComponent } from '../../shared/platform-dot.component';
import { DeliveryBadgeComponent } from './delivery-badge.component';
import { PublishResultComponent, ResultRow } from './publish-result.component';
import { toBlocks, plainText } from './markdown-blocks';
import { splitThread } from './thread-splitter';
import { BlogPreviewComponent } from './previews/blog-preview.component';
import { MediumPreviewComponent } from './previews/medium-preview.component';
import { SubstackPreviewComponent } from './previews/substack-preview.component';
import { LinkedinPreviewComponent } from './previews/linkedin-preview.component';
import { TwitterPreviewComponent } from './previews/twitter-preview.component';

const OPEN_URLS: Partial<Record<Platform, string>> = {
  [Platform.Medium]: 'https://medium.com/new-story',
};

@Component({
  selector: 'app-publish-modal',
  standalone: true,
  imports: [
    A11yModule,
    PlatformDotComponent,
    DeliveryBadgeComponent,
    PublishResultComponent,
    BlogPreviewComponent,
    MediumPreviewComponent,
    SubstackPreviewComponent,
    LinkedinPreviewComponent,
    TwitterPreviewComponent,
  ],
  templateUrl: './publish-modal.component.html',
  styleUrl: './publish-modal.component.scss',
})
export class PublishModalComponent implements OnDestroy {
  private readonly publishProgress = inject(PublishProgressService);
  private readonly destroyRef = inject(DestroyRef);

  readonly visible = input.required<boolean>();
  readonly content = input.required<ContentDetail>();
  readonly connectedPlatforms = input.required<PlatformConnectionStatus[]>();
  readonly mode = input<'publish' | 'schedule'>('publish');

  /** The time picked in schedule mode. The page does the scheduling. */
  readonly schedule = output<string>();
  /** PBA has answered the publish request, so the content may have changed. */
  readonly sent = output<void>();
  readonly cancel = output<void>();

  readonly publishable = PUBLISHABLE_PLATFORMS;
  readonly meta = PLATFORM_META;

  private readonly selected = signal<Platform[]>([]);
  readonly activeTab = signal<Platform | null>(null);
  readonly scheduledAt = signal('');
  readonly result = signal<ResultRow[] | null>(null);

  private following = new Subscription();

  constructor() {
    effect(() => {
      if (this.visible()) {
        this.selected.set([]);
        this.scheduledAt.set('');
        this.result.set(null);
      }
      // Hiding the modal does not destroy it, so stop following the last post either way.
      this.stopFollowing();
    });
  }

  ngOnDestroy(): void {
    this.stopFollowing();
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.visible() && !this.result()) this.onCancel();
  }

  // --- derived content ---
  readonly blocks = computed(() => toBlocks(this.content().body ?? ''));
  readonly plain = computed(() => plainText(this.content().body ?? ''));
  /** Derived, presentation-only subtitle = first paragraph (never persisted). */
  readonly subtitle = computed(() => this.blocks().find((b) => b.type === 'p')?.text ?? '');

  // --- destinations ---
  readonly selectedPlatforms = computed<Platform[]>(() => {
    const primary = this.content().primaryPlatform;
    const secondary = this.selected();
    return [primary, ...secondary.filter((p) => p !== primary)];
  });

  readonly summary = computed(() => {
    const sel = this.selectedPlatforms();
    const auto = sel.filter((p) => PLATFORM_META[p].delivery === 'auto').length;
    return { n: sel.length, auto, manual: sel.length - auto };
  });

  isPrimary(p: Platform): boolean {
    return p === this.content().primaryPlatform;
  }
  isSelected(p: Platform): boolean {
    return this.selectedPlatforms().includes(p);
  }
  isConnected(p: Platform): boolean {
    return this.connectedPlatforms().some((c) => c.platform === p && c.isConnected);
  }
  toggle(p: Platform): void {
    if (this.isPrimary(p) || this.mode() === 'schedule') return;
    const cur = this.selected();
    this.selected.set(cur.includes(p) ? cur.filter((x) => x !== p) : [...cur, p]);
  }

  /** Usage string per destination: char count for capped platforms, tweet count for Twitter. */
  usage(p: Platform): string {
    const limit = PLATFORM_META[p].charLimit;
    if (p === Platform.Twitter) return `${splitThread(this.plain(), 280).length} tweets`;
    if (limit) return `${this.plain().length}/${limit}`;
    return '';
  }
  overLimit(p: Platform): boolean {
    const limit = PLATFORM_META[p].charLimit;
    return p !== Platform.Twitter && !!limit && this.plain().length > limit;
  }
  badge(p: Platform) {
    return deliveryBadge(PLATFORM_META[p], this.isConnected(p));
  }

  // --- preview tabs ---
  readonly tabs = computed(() => this.selectedPlatforms());
  setTab(p: Platform): void {
    this.activeTab.set(p);
  }
  currentTab = computed(() => this.activeTab() ?? this.selectedPlatforms()[0] ?? null);

  caption(p: Platform): string {
    const m = PLATFORM_META[p];
    if (m.delivery === 'manual') return `How it appears on ${m.label} · you post this one`;
    return this.isConnected(p)
      ? `How it appears on ${m.label} · deploys automatically`
      : `How it appears on ${m.label} · connect to auto-deploy`;
  }

  asInputValue(e: Event): string {
    return (e.target as HTMLInputElement).value;
  }

  readonly canConfirm = computed(
    () => this.selectedPlatforms().length > 0 && !(this.mode() === 'schedule' && !this.scheduledAt())
  );

  onConfirm(): void {
    const scheduled = this.mode() === 'schedule' && !!this.scheduledAt();
    this.result.set(this.buildRows(scheduled));
    if (scheduled) this.schedule.emit(new Date(this.scheduledAt()).toISOString());
    else this.publishNow();
  }

  private publishNow(): void {
    const { id, platformPublishes } = this.content();
    const publishing = this.publishProgress
      .publish(id, this.selectedPlatforms(), platformPublishes)
      .subscribe({
        next: (before) => {
          for (const { platform } of this.result()?.filter((r) => r.state === 'publishing') ?? [])
            this.follow(platform, this.publishProgress.watch(id, platform, before.get(platform) ?? null));
        },
        complete: () => this.sent.emit(),
      });
    // Stops listening only. The publish itself runs on.
    this.destroyRef.onDestroy(() => publishing.unsubscribe());
  }

  onCancel(): void {
    this.cancel.emit();
  }

  retry(p: Platform): void {
    this.follow(p, this.publishProgress.retry(this.content().id, p));
  }

  private buildRows(scheduled: boolean): ResultRow[] {
    return this.selectedPlatforms().map((p) => {
      const m = PLATFORM_META[p];
      if (scheduled) {
        return { platform: p, code: m.code, label: m.label, mode: 'scheduled', state: 'scheduled', scheduledAt: this.scheduledAt() };
      }
      if (m.delivery === 'manual' || !this.isConnected(p)) {
        return {
          platform: p, code: m.code, label: m.label, mode: 'manual', state: 'ready',
          copyText: this.content().body ?? '', openUrl: OPEN_URLS[p],
        };
      }
      return { platform: p, code: m.code, label: m.label, mode: 'auto', state: 'publishing' };
    });
  }

  private follow(platform: Platform, progress: Observable<PublishProgress>): void {
    this.following.add(
      progress.subscribe(({ state, url, message }) =>
        this.result.update(
          (rows) => rows?.map((r) => (r.platform === platform ? { ...r, state, url, message } : r)) ?? null
        )
      )
    );
  }

  private stopFollowing(): void {
    this.following.unsubscribe();
    this.following = new Subscription();
  }
}
