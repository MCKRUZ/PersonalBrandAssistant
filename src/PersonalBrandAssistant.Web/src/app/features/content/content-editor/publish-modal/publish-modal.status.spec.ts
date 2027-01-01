import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MessageService } from 'primeng/api';
import { errorInterceptor } from '../../../../core/interceptors/error.interceptor';
import { PublishModalComponent } from './publish-modal.component';
import { ContentStatus, ContentType, Platform } from '../../models/content.model';
import type { ContentDetail, PlatformConnectionStatus } from '../../models/content.model';

const STATUS_URL = '/api/content/c1/publish-status';
const RETRY_URL = '/api/content/c1/retry/LinkedIn';
const PUBLISH_URL = '/api/content/c1/publish';
const POLL_MS = 2000;

/**
 * What GET /publish-status really answers (PublishStatusDto + PlatformPublishDto), written out as
 * plain JSON on purpose: a fake typed by the web model repeats the web model's mistakes.
 */
function apiStatus(over: Record<string, unknown>) {
  return {
    contentId: 'c1',
    isPosting: over['isPosting'] ?? false,
    platforms: [
      {
        id: 'p1',
        platform: 'LinkedIn',
        publishStatus: 'Failed',
        publishedUrl: null,
        publishedAt: '2026-01-01T09:00:00+00:00',
        errorMessage: 'LinkedIn returned 401',
        retryCount: 0,
        nextRetryAt: null,
        isPosting: false,
        ...over,
      },
    ],
  };
}

const content = {
  id: 'c1',
  title: 'A Post',
  contentType: ContentType.LinkedInPost,
  status: ContentStatus.Approved,
  primaryPlatform: Platform.LinkedIn,
  targetPlatforms: [Platform.LinkedIn],
  voiceScore: null,
  tags: [],
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  scheduledAt: null,
  publishedAt: null,
  platformPublishes: [],
  body: 'Body',
  viralityPrediction: null,
  sourceIdeaId: null,
  parentContentId: null,
  children: [],
} as ContentDetail;

const connected = [{ platform: Platform.LinkedIn, isConnected: true }] as PlatformConnectionStatus[];

describe('PublishModalComponent against the real API responses', () => {
  let fixture: ComponentFixture<PublishModalComponent>;
  let http: HttpTestingController;
  let toast: jasmine.SpyObj<MessageService>;

  beforeEach(async () => {
    toast = jasmine.createSpyObj('MessageService', ['add']);
    await TestBed.configureTestingModule({
      imports: [PublishModalComponent],
      providers: [
        // As in the app: this interceptor pops up its own message for every failed request.
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        { provide: MessageService, useValue: toast },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(PublishModalComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.componentRef.setInput('visible', true);
    fixture.componentRef.setInput('content', content);
    fixture.componentRef.setInput('connectedPlatforms', connected);
    fixture.detectChanges();
  });

  function row(): HTMLElement {
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('.result-row[data-platform="LinkedIn"]');
  }
  function retryButton(): HTMLButtonElement | undefined {
    return Array.from(row().querySelectorAll('button')).find((b) => b.textContent?.includes('Retry'));
  }
  function pollAnswers(over: Record<string, unknown>): void {
    tick(POLL_MS);
    http.expectOne(STATUS_URL).flush(apiStatus(over));
  }
  /** Presses Publish and answers the look at what is on record before anything is sent. */
  function publish(onRecord: unknown = { contentId: 'c1', isPosting: false, platforms: [] }): void {
    fixture.componentInstance.onConfirm();
    http.expectOne(STATUS_URL).flush(onRecord as object);
    http.expectOne(PUBLISH_URL).flush(null);
  }
  function publishAndFail(): void {
    publish();
    pollAnswers({});
  }

  it('shows a platform that published, with its link', fakeAsync(() => {
    publish();
    pollAnswers({ publishStatus: 'Published', publishedUrl: 'https://linkedin.com/p/1', errorMessage: null });

    expect(row().textContent).toContain('Published');
    expect(row().querySelector('a')?.getAttribute('href')).toBe('https://linkedin.com/p/1');
    fixture.destroy();
  }));

  it('shows a platform that failed, why, and a Retry button', fakeAsync(() => {
    publishAndFail();

    expect(row().textContent).toContain('Failed');
    expect(row().textContent).toContain('LinkedIn returned 401');
    expect(retryButton()).toBeDefined();
    fixture.destroy();
  }));

  /** Clicks Retry, answers the look at the current failure, and returns the retry request itself. */
  function clickRetry() {
    retryButton()!.click();
    http.expectOne(STATUS_URL).flush(apiStatus({}));
    return http.expectOne(RETRY_URL);
  }
  function retryAnswers(answer: Record<string, unknown>): void {
    clickRetry().flush({ outcome: 'Failed', message: null, publishedUrl: null, waitingUntil: null, ...answer });
  }

  it('does not call a running retry failed because of the failure it is retrying', fakeAsync(() => {
    publishAndFail();
    // The web server gives up on a long upload while the API is still posting.
    clickRetry().flush(null, { status: 504, statusText: 'Gateway Timeout' });

    pollAnswers({});
    expect(row().textContent).toContain('Publishing');
    expect(retryButton()).toBeUndefined();

    pollAnswers({ retryCount: 1, errorMessage: 'LinkedIn returned 500' });
    expect(row().textContent).toContain('LinkedIn returned 500');
    expect(retryButton()).toBeDefined();
    fixture.destroy();
  }));

  it('does not take a failure from before this publish for the new one', fakeAsync(() => {
    // The page can hold less than the server does: a retry since then raised the count.
    fixture.componentRef.setInput('content', { ...content, platformPublishes: apiStatus({}).platforms });
    fixture.detectChanges();
    publish(apiStatus({ retryCount: 1 }));

    pollAnswers({ retryCount: 1 });
    expect(row().textContent).toContain('Publishing');
    pollAnswers({ id: 'p2' });
    expect(row().textContent).toContain('Failed');
    fixture.destroy();
  }));

  it('shows a retry that worked', fakeAsync(() => {
    publishAndFail();
    retryAnswers({ outcome: 'Published', publishedUrl: 'https://linkedin.com/p/2' });

    expect(row().textContent).toContain('Published');
    expect(row().querySelector('a')?.getAttribute('href')).toBe('https://linkedin.com/p/2');
    fixture.destroy();
  }));

  it('shows a retry that failed again, with the new reason', fakeAsync(() => {
    publishAndFail();
    retryAnswers({ outcome: 'Failed', message: 'LinkedIn returned 500' });

    expect(row().textContent).toContain('LinkedIn returned 500');
    expect(retryButton()).toBeDefined();
    fixture.destroy();
  }));

  it('says a retry was skipped because the post is still scheduled', fakeAsync(() => {
    publishAndFail();
    retryAnswers({ outcome: 'StillScheduled', waitingUntil: '2026-01-05T15:00:00+00:00' });

    expect(row().textContent).toContain('Still scheduled');
    expect(row().textContent).toContain('Nothing was sent now');
    expect(row().textContent).toContain('2026');
    expect(retryButton()).toBeUndefined();
    fixture.destroy();
  }));

  it('says a retry was skipped because the post is already out', fakeAsync(() => {
    publishAndFail();
    retryAnswers({ outcome: 'AlreadyPublished' });

    expect(row().textContent).toContain('already posted, so nothing was sent again');
    fixture.destroy();
  }));

  it('says a retry was skipped while another is posting, then shows how that one ended', fakeAsync(() => {
    publishAndFail();
    retryAnswers({ outcome: 'AlreadyPosting' });
    expect(row().textContent).toContain('already being posted, so this retry was skipped');

    pollAnswers({ publishStatus: 'Published', publishedUrl: 'https://linkedin.com/p/3' });
    expect(row().querySelector('a')?.getAttribute('href')).toBe('https://linkedin.com/p/3');
    fixture.destroy();
  }));

  it('shows how it ended when there is no failure left to retry', fakeAsync(() => {
    publishAndFail();
    clickRetry().flush('No failed publish found', { status: 404, statusText: 'Not Found' });
    http.expectOne(STATUS_URL).flush(apiStatus({ publishStatus: 'Published' }));

    expect(row().textContent).toContain('Published');
    fixture.destroy();
  }));

  it('stops the spinner when no answer ever comes', fakeAsync(() => {
    publish();
    for (let waited = 0; waited < 180_000; waited += POLL_MS) {
      tick(POLL_MS);
      http.match(STATUS_URL).forEach((r) => r.flush({ contentId: 'c1', isPosting: false, platforms: [] }));
    }

    expect(row().textContent).toContain('Not confirmed');
    expect(retryButton()).toBeUndefined();
    fixture.destroy();
  }));

  it('keeps waiting, with no Retry, for as long as the post is being sent', fakeAsync(() => {
    publish();
    for (let waited = 0; waited < 400_000; waited += POLL_MS) pollAnswers({ retryCount: 1, isPosting: true });

    expect(row().textContent).toContain('Publishing');
    expect(retryButton()).toBeUndefined();

    pollAnswers({ retryCount: 1 });
    expect(retryButton()).toBeDefined();
    fixture.destroy();
  }));

  it('still publishes when it cannot see what is on record', fakeAsync(() => {
    fixture.componentInstance.onConfirm();
    http.expectOne(STATUS_URL).flush(null, { status: 500, statusText: 'Server Error' });

    expect(http.expectOne(PUBLISH_URL).request.body).toEqual({ targetPlatforms: [Platform.LinkedIn] });
    fixture.destroy();
  }));

  it('still publishes when the page is left straight after the click', fakeAsync(() => {
    const sent = jasmine.createSpy('sent');
    fixture.componentInstance.sent.subscribe(sent);
    fixture.componentInstance.onConfirm();
    fixture.destroy();
    expect(sent).not.toHaveBeenCalled();

    http.expectOne(STATUS_URL).flush({ contentId: 'c1', isPosting: false, platforms: [] });
    expect(http.expectOne(PUBLISH_URL).request.method).toBe('POST');
  }));

  it('tells the page once PBA has answered, also when it answered with an error', fakeAsync(() => {
    const sent = jasmine.createSpy('sent');
    fixture.componentInstance.sent.subscribe(sent);
    fixture.componentInstance.onConfirm();
    http.expectOne(STATUS_URL).flush({ contentId: 'c1', isPosting: false, platforms: [] });
    expect(sent).not.toHaveBeenCalled();

    http.expectOne(PUBLISH_URL).flush(null, { status: 504, statusText: 'Gateway Timeout' });
    expect(sent).toHaveBeenCalledTimes(1);
    fixture.destroy();
  }));

  // "Server error, please try again" beside a post that is still going out invites a duplicate.
  it('raises no message of its own while the web server has given up but the post goes on', fakeAsync(() => {
    publishAndFail();
    clickRetry().flush(null, { status: 504, statusText: 'Gateway Timeout' });
    tick(POLL_MS);
    http.expectOne(STATUS_URL).flush(null, { status: 502, statusText: 'Bad Gateway' });

    expect(toast.add).not.toHaveBeenCalled();
    expect(row().textContent).toContain('Publishing');
    fixture.destroy();
  }));

  it('sends the retry even if the window is closed straight after the click', fakeAsync(() => {
    publishAndFail();
    retryButton()!.click();
    fixture.componentRef.setInput('visible', false);
    fixture.detectChanges();

    http.expectOne(STATUS_URL).flush(apiStatus({}));
    http.expectOne(RETRY_URL).flush({ outcome: 'Published', message: null, publishedUrl: null, waitingUntil: null });
    expect().nothing();
    fixture.destroy();
  }));

  it('looks up how a retry ended when the server broke down after posting', fakeAsync(() => {
    publishAndFail();
    clickRetry().flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne(STATUS_URL).flush(apiStatus({ publishStatus: 'Published' }));

    expect(row().textContent).toContain('Published');
    fixture.destroy();
  }));

  it('follows an attempt that is still running after an unexpected error', fakeAsync(() => {
    publishAndFail();
    clickRetry().flush(null, { status: 503, statusText: 'Unavailable' });
    http.expectOne(STATUS_URL).flush(apiStatus({ isPosting: true }));
    expect(row().textContent).toContain('Publishing');

    pollAnswers({ publishStatus: 'Published' });
    expect(row().textContent).toContain('✓ Published');
    fixture.destroy();
  }));

  it('sends nothing when it cannot see the current state first', fakeAsync(() => {
    publishAndFail();
    retryButton()!.click();
    http.expectOne(STATUS_URL).flush(null, { status: 500, statusText: 'Server Error' });

    http.expectNone(RETRY_URL);
    expect(row().textContent).toContain('nothing was sent');
    fixture.destroy();
  }));
});
