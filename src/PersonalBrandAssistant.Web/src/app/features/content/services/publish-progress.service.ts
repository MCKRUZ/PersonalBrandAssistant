import { Injectable, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import {
  EMPTY,
  Observable,
  ReplaySubject,
  catchError,
  concat,
  defaultIfEmpty,
  defer,
  exhaustMap,
  filter,
  ignoreElements,
  map,
  of,
  startWith,
  switchMap,
  take,
  takeWhile,
  tap,
  timer,
} from 'rxjs';
import { Platform, PublishStatus, RetryOutcome } from '../models/content.model';
import type { PlatformPublish, PublishRetryResult, PublishStatusResponse } from '../models/content.model';
import { ContentService } from './content.service';

const POLL_MS = 2000;
/** How long to go without a sign that the post is being sent before giving up on it. */
const POLL_CAP_MS = 180_000;
/** The web server gives up waiting after a minute. The API carries on posting regardless. */
const GATEWAY_GAVE_UP = [0, 502, 504];

export interface PublishProgress {
  state: 'publishing' | 'published' | 'failed' | 'waiting' | 'unconfirmed';
  url?: string;
  message?: string;
}

const UNCONFIRMED: PublishProgress = {
  state: 'unconfirmed',
  message: 'PBA has not confirmed this yet. It may still go out, so check the platform before you try again.',
};

/**
 * Names one attempt. A failed post stays marked failed for the whole of its retry, so a failure only
 * counts as news when it is not the attempt already known about.
 */
function attemptKey(publish: PlatformPublish | undefined): string | null {
  return publish ? `${publish.id}:${publish.retryCount}` : null;
}

/** Follows a post, or a retry of one, until it is known how it ended. */
@Injectable({ providedIn: 'root' })
export class PublishProgressService {
  private readonly content = inject(ContentService);

  /** Emits once, when the platform has an outcome other than the `before` attempt. */
  watch(contentId: string, platform: Platform, before: string | null): Observable<PublishProgress> {
    return this.poll(contentId, timer(POLL_MS, POLL_MS)).pipe(
      map((status) => outcomeOf(rowOf(status, platform), before)),
      filter((progress) => progress !== null),
      take(1),
      defaultIfEmpty(UNCONFIRMED)
    );
  }

  /** Emits once, when PBA is sending this post nowhere. Its other platforms run after the first one is out. */
  whenQuiet(contentId: string): Observable<void> {
    return this.poll(contentId, timer(POLL_MS, POLL_MS).pipe(startWith(0))).pipe(
      filter((status) => !status.isPosting),
      take(1),
      map(() => undefined),
      defaultIfEmpty(undefined)
    );
  }

  /**
   * Publishes at once and sees it through, even if the page is left straight away. Emits the attempts that
   * were on record just before, the `before` to give `watch`, and completes when PBA has answered.
   * `known` is the page's own copy of those attempts. It can be older than the last retry, so it only
   * stands in when PBA cannot be asked.
   */
  publish(contentId: string, platforms: Platform[], known: PlatformPublish[]): Observable<Map<Platform, string>> {
    const before = new ReplaySubject<Map<Platform, string>>();
    this.content
      .getPublishStatus(contentId)
      .pipe(
        map((status) => status.platforms),
        catchError(() => of(known)),
        switchMap((onRecord) =>
          concat(
            of(attemptKeys(onRecord)),
            // How it ended is read from the status, because this request can time out while the post goes on.
            this.content.publish(contentId, { targetPlatforms: platforms }).pipe(
              ignoreElements(),
              catchError(() => EMPTY)
            )
          )
        )
      )
      .subscribe(before);
    return before.asObservable();
  }

  /** Sends the retry at once and sees it through, whether or not anyone is still following it. */
  retry(contentId: string, platform: Platform): Observable<PublishProgress> {
    const attempt = this.current(contentId, platform).pipe(
      map(attemptKey),
      catchError(() => of(undefined)),
      switchMap((before) =>
        before === undefined
          ? of<PublishProgress>({ state: 'failed', message: 'PBA did not answer, so nothing was sent.' })
          : this.sendRetry(contentId, platform, before)
      )
    );
    const progress = new ReplaySubject<PublishProgress>();
    concat(of<PublishProgress>({ state: 'publishing' }), attempt).subscribe(progress);
    return progress.asObservable();
  }

  private sendRetry(contentId: string, platform: Platform, before: string | null): Observable<PublishProgress> {
    return this.content.retryPlatform(contentId, platform).pipe(
      switchMap((result) => {
        const progress = describe(result);
        return result.outcome === RetryOutcome.AlreadyPosting
          ? concat(of(progress), this.watch(contentId, platform, before))
          : of(progress);
      }),
      catchError((error: HttpErrorResponse) => {
        if (GATEWAY_GAVE_UP.includes(error.status)) return this.watch(contentId, platform, before);
        // A 404 means another attempt got there first, and a 500 can come after the post went out.
        return this.current(contentId, platform).pipe(
          switchMap((publish) =>
            publish?.isPosting
              ? this.watch(contentId, platform, before)
              : of(outcomeOf(publish, before) ?? UNCONFIRMED)
          ),
          catchError(() => of(UNCONFIRMED))
        );
      })
    );
  }

  private current(contentId: string, platform: Platform): Observable<PlatformPublish | undefined> {
    return this.content.getPublishStatus(contentId).pipe(map((status) => rowOf(status, platform)));
  }

  /** Reads the status on each tick, and completes once nothing has been sent for too long. */
  private poll(contentId: string, ticks: Observable<number>): Observable<PublishStatusResponse> {
    return defer(() => {
      let giveUpAt = Date.now() + POLL_CAP_MS;
      return ticks.pipe(
        takeWhile(() => Date.now() < giveUpAt),
        exhaustMap(() => this.content.getPublishStatus(contentId).pipe(catchError(() => EMPTY))),
        tap((status) => {
          if (status.isPosting) giveUpAt = Date.now() + POLL_CAP_MS;
        })
      );
    });
  }
}

function attemptKeys(publishes: PlatformPublish[]): Map<Platform, string> {
  return new Map(publishes.map((p) => [p.platform, attemptKey(p)!]));
}

function rowOf(status: PublishStatusResponse, platform: Platform): PlatformPublish | undefined {
  return status.platforms.find((p) => p.platform === platform);
}

function outcomeOf(publish: PlatformPublish | undefined, before: string | null): PublishProgress | null {
  if (publish?.publishStatus === PublishStatus.Published)
    return { state: 'published', url: publish.publishedUrl ?? undefined };
  if (publish?.isPosting) return null;
  if (publish?.publishStatus === PublishStatus.Failed && attemptKey(publish) !== before)
    return { state: 'failed', message: publish.errorMessage ?? undefined };
  return null;
}

function describe(result: PublishRetryResult): PublishProgress {
  const url = result.publishedUrl ?? undefined;
  switch (result.outcome) {
    case RetryOutcome.Published:
      return { state: 'published', url };
    case RetryOutcome.AlreadyPublished:
      return { state: 'published', url, message: 'It was already posted, so nothing was sent again.' };
    case RetryOutcome.AlreadyPosting:
      return { state: 'publishing', message: 'It is already being posted, so this retry was skipped.' };
    case RetryOutcome.StillScheduled:
      return { state: 'waiting', message: `Nothing was sent now. PBA will send it ${slot(result.waitingUntil)}.` };
    case RetryOutcome.Failed:
      return { state: 'failed', message: result.message ?? undefined };
  }
}

function slot(waitingUntil: string | null): string {
  if (!waitingUntil) return 'at its scheduled time';
  const when = new Date(waitingUntil).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
  return `at its scheduled time, ${when}`;
}
