import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { FailedPostsComponent } from './failed-posts.component';
import { ContentStore } from '../../stores/content.store';
import { Platform } from '../../models/content.model';

const FAILURES_URL = '/api/content/publish-failures';
const LIST_URL = '/api/content?page=1&pageSize=1000';

/** What GET /publish-failures really answers (PublishFailureDto), as plain JSON. */
function apiFailure(id: string, platform: string, over: Record<string, unknown> = {}) {
  return {
    contentId: id,
    title: `Clip ${id}`,
    contentType: 'SocialClip',
    scheduledAt: '2026-01-01T09:00:00+00:00',
    publish: {
      id: `p-${id}`, platform, publishStatus: 'Failed', publishedUrl: null,
      publishedAt: '2026-01-01T09:00:00+00:00', errorMessage: `${platform} said no`, retryCount: 0, nextRetryAt: null,
      isPosting: false,
      ...over,
    },
  };
}

describe('FailedPostsComponent', () => {
  let fixture: ComponentFixture<FailedPostsComponent>;
  let http: HttpTestingController;
  let store: InstanceType<typeof ContentStore>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [FailedPostsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(ContentStore);
    fixture = TestBed.createComponent(FailedPostsComponent);
  });

  function load(...failures: unknown[]): void {
    store.loadFailures();
    http.expectOne(FAILURES_URL).flush(failures);
  }
  function text(): string {
    fixture.detectChanges();
    return fixture.nativeElement.textContent.replace(/\s+/g, ' ').trim();
  }
  function retryButtons(): HTMLButtonElement[] {
    fixture.detectChanges();
    return Array.from(fixture.nativeElement.querySelectorAll('[data-testid="retry-failed"]'));
  }
  function clickRetry(id: string, platform: string) {
    retryButtons()[0].click();
    http.expectOne(`/api/content/${id}/publish-status`)
      .flush({ contentId: id, isPosting: false, platforms: [apiFailure(id, platform).publish] });
    return http.expectOne(`/api/content/${id}/retry/${platform}`);
  }
  /** After a post went out, the page waits until PBA sends nothing more for it, then reads both lists again. */
  function quietThenRefresh(id: string, ...failures: unknown[]): void {
    http.expectOne(`/api/content/${id}/publish-status`).flush({ contentId: id, isPosting: false, platforms: [] });
    refresh(...failures);
  }
  function refresh(...failures: unknown[]): void {
    http.expectOne(LIST_URL).flush({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    http.expectOne(FAILURES_URL).flush(failures);
  }
  const answer = (over: Record<string, unknown>) =>
    ({ outcome: 'Failed', message: null, publishedUrl: null, waitingUntil: null, ...over });

  it('shows nothing when no post failed', () => {
    load();
    expect(text()).toBe('');
  });

  it('names each failed post, its platform and the reason, with a Retry each', () => {
    load(apiFailure('1', 'LinkedIn'), apiFailure('2', 'TikTok'));

    expect(text()).toContain('2 posts did not go out');
    expect(text()).toContain('Clip 2');
    expect(text()).toContain('Failed on TikTok');
    expect(text()).toContain('TikTok said no');
    expect(text()).toContain('Check TikTok before you retry');
    expect(retryButtons().length).toBe(2);
    expect(store.failedOn().get('1')).toEqual([Platform.LinkedIn]);
  });

  it('says so when it could not check, instead of looking healthy', () => {
    store.loadFailures();
    http.expectOne(FAILURES_URL).flush(null, { status: 500, statusText: 'Server Error' });

    expect(text()).toContain('could not check for failed posts');
  });

  it('keeps the failures it knows about when a later check does not work', () => {
    load(apiFailure('1', 'LinkedIn'));
    store.loadFailures();
    http.expectOne(FAILURES_URL).flush(null, { status: 500, statusText: 'Server Error' });

    expect(text()).toContain('could not check for failed posts');
    expect(text()).toContain('Clip 1');
  });

  it('counts posts, not platforms', () => {
    load(apiFailure('1', 'LinkedIn'), apiFailure('1', 'TikTok', { id: 'p-1b' }));

    expect(text()).toContain('1 post did not go out');
    expect(retryButtons().length).toBe(2);
  });

  // Someone may have clicked Retry in the publish window, in another tab or before a reload, or the
  // scheduled post itself may be going out.
  it('offers no Retry while the post is being sent by someone else, then shows how it ended', fakeAsync(() => {
    load(apiFailure('1', 'LinkedIn', { isPosting: true }));
    expect(text()).toContain('Publishing…');
    expect(retryButtons().length).toBe(0);

    const status = (over: Record<string, unknown>) => {
      tick(2000);
      http.expectOne('/api/content/1/publish-status').flush({
        contentId: '1', isPosting: over['isPosting'] ?? false, platforms: [apiFailure('1', 'LinkedIn', over).publish],
      });
    };
    status({ isPosting: true });
    expect(retryButtons().length).toBe(0);

    status({ retryCount: 1, errorMessage: 'LinkedIn returned 500' });
    expect(text()).toContain('LinkedIn returned 500');
    expect(retryButtons().length).toBe(1);
  }));

  // A held clip's other platforms run once its first one is out, and can fail in their turn.
  it('lists a platform that fails after the retry of another worked', fakeAsync(() => {
    load(apiFailure('1', 'Instagram'));
    clickRetry('1', 'Instagram').flush(answer({ outcome: 'Published' }));

    http.expectOne('/api/content/1/publish-status').flush({ contentId: '1', isPosting: true, platforms: [] });
    http.expectNone(FAILURES_URL);
    tick(2000);
    quietThenRefresh('1', apiFailure('1', 'LinkedIn', { id: 'p-1b' }));

    expect(text()).toContain('✓ Published');
    expect(text()).toContain('LinkedIn said no');
    expect(text()).toContain('1 post did not go out');
  }));

  // Another post's retry refreshes the list by itself. That must not undo what this row already says...
  it('keeps "Not confirmed" when another post refreshes the list', () => {
    load(apiFailure('1', 'LinkedIn'), apiFailure('2', 'TikTok'));
    clickRetry('1', 'LinkedIn').flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne('/api/content/1/publish-status').flush({ contentId: '1', isPosting: false, platforms: [] });
    expect(text()).toContain('Not confirmed');

    clickRetry('2', 'TikTok').flush(answer({ outcome: 'Published' }));
    quietThenRefresh('2', apiFailure('1', 'LinkedIn'));

    expect(text()).toContain('Not confirmed');
    expect(retryButtons().length).toBe(0);
  });

  it('replaces "Not confirmed" once the server has recorded how that attempt failed', () => {
    load(apiFailure('1', 'LinkedIn'), apiFailure('2', 'TikTok'));
    clickRetry('1', 'LinkedIn').flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne('/api/content/1/publish-status').flush({ contentId: '1', isPosting: false, platforms: [] });

    clickRetry('2', 'TikTok').flush(answer({ outcome: 'Published' }));
    quietThenRefresh('2', apiFailure('1', 'LinkedIn', { retryCount: 1, errorMessage: 'LinkedIn returned 503' }));

    expect(text()).toContain('LinkedIn returned 503');
    expect(text()).not.toContain('Not confirmed');
  });

  // ...unless the server knows something newer: a post that was waiting has since failed at its slot.
  it('shows a new failure of a post that was still scheduled', () => {
    load(apiFailure('1', 'LinkedIn'), apiFailure('2', 'TikTok'));
    clickRetry('1', 'LinkedIn').flush(answer({ outcome: 'StillScheduled', waitingUntil: '2026-01-05T15:00:00Z' }));
    clickRetry('2', 'TikTok').flush(answer({ outcome: 'Published' }));
    quietThenRefresh('2', apiFailure('1', 'LinkedIn', { id: 'p-new', errorMessage: 'LinkedIn returned 503' }));

    expect(text()).toContain('LinkedIn returned 503');
    expect(text()).not.toContain('Still scheduled');
  });

  it('forgets a post that went out once the page is opened again', () => {
    load(apiFailure('1', 'LinkedIn'));
    clickRetry('1', 'LinkedIn').flush(answer({ outcome: 'Published' }));
    quietThenRefresh('1');

    load();
    expect(text()).toBe('');
  });

  it('takes the post off the count and the board mark once a retry worked', () => {
    load(apiFailure('1', 'LinkedIn'));
    const request = clickRetry('1', 'LinkedIn');
    expect(text()).toContain('Publishing…');
    expect(retryButtons().length).toBe(0);

    request.flush(answer({ outcome: 'Published', publishedUrl: 'https://linkedin.com/p/1' }));
    quietThenRefresh('1');

    expect(text()).toContain('✓ Published');
    expect(text()).not.toContain('did not go out');
    expect(fixture.nativeElement.querySelector('a').getAttribute('href')).toBe('https://linkedin.com/p/1');
    expect(store.failedOn().size).toBe(0);
  });

  it('shows the new reason and offers Retry again when the retry failed', () => {
    load(apiFailure('1', 'LinkedIn'));
    clickRetry('1', 'LinkedIn').flush(answer({ message: 'LinkedIn returned 500' }));

    expect(text()).toContain('Failed on LinkedIn. LinkedIn returned 500');
    expect(text()).not.toContain('said no');
    expect(retryButtons().length).toBe(1);
  });

  it('says a retry was skipped because the post is still scheduled', () => {
    load(apiFailure('1', 'LinkedIn'));
    clickRetry('1', 'LinkedIn').flush(answer({ outcome: 'StillScheduled', waitingUntil: '2026-01-05T15:00:00Z' }));

    expect(text()).toContain('Still scheduled');
    expect(text()).toContain('Nothing was sent now');
    expect(retryButtons().length).toBe(0);
  });

  it('says a retry was skipped because another is already posting', () => {
    load(apiFailure('1', 'LinkedIn'));
    clickRetry('1', 'LinkedIn').flush(answer({ outcome: 'AlreadyPosting' }));

    expect(text()).toContain('already being posted, so this retry was skipped');
    expect(retryButtons().length).toBe(0);
  });

  it('does not offer a second Retry when the page is reopened during one', () => {
    load(apiFailure('1', 'LinkedIn'));
    clickRetry('1', 'LinkedIn');

    load(apiFailure('1', 'LinkedIn'));

    expect(text()).toContain('Publishing…');
    expect(retryButtons().length).toBe(0);
  });
});
