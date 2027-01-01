import { computed, inject } from '@angular/core';
import { signalStore, withState, withComputed, withMethods, patchState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { Observable, pipe, switchMap, tap } from 'rxjs';
import { tapResponse } from '@ngrx/operators';
import { ContentService } from '../services/content.service';
import { PublishProgress, PublishProgressService } from '../services/publish-progress.service';
import { Content, ContentFilterState, ContentStatus, Platform, PublishFailure } from '../models/content.model';
import { LEGAL_TRANSITIONS } from '../content-list/content-display.utils';

// Upper bound for the single load-all fetch (the redesign renders the full pipeline client-side).
const LOAD_ALL_PAGE_SIZE = 1000;

const ALL_STATUSES: ContentStatus[] = [
  ContentStatus.Idea,
  ContentStatus.Draft,
  ContentStatus.Review,
  ContentStatus.Approved,
  ContentStatus.Scheduled,
  ContentStatus.Published,
  ContentStatus.Archived,
];

/** A failed post, and how its retry is going once someone has asked for one. */
export type FailedPost = PublishFailure & { progress?: PublishProgress };

type ContentStoreState = {
  // Load-all source of truth (Content Studio redesign).
  allContents: Content[];
  activeStatus: ContentStatus | null;
  search: string;
  filters: Partial<ContentFilterState>;
  viewMode: 'board' | 'grid' | 'table';

  failures: FailedPost[];
  /** The check for failed posts did not work, so an empty list proves nothing. */
  failuresUnknown: boolean;

  loading: boolean;
  error: string | null;
};

const initialState: ContentStoreState = {
  allContents: [],
  activeStatus: null,
  search: '',
  filters: {},
  viewMode: 'board',
  failures: [],
  failuresUnknown: false,
  loading: false,
  error: null,
};

/** The same platform of the same post. A later attempt at it can have a record of its own. */
function samePost(a: PublishFailure, b: PublishFailure): boolean {
  return a.contentId === b.contentId && a.publish.platform === b.publish.platform;
}

function sameAttempt(a: PublishFailure, b: PublishFailure): boolean {
  return a.publish.id === b.publish.id && a.publish.retryCount === b.publish.retryCount;
}

function emptyCounts(): Record<ContentStatus, number> {
  return ALL_STATUSES.reduce(
    (acc, s) => ((acc[s] = 0), acc),
    {} as Record<ContentStatus, number>
  );
}

export const ContentStore = signalStore(
  { providedIn: 'root' },
  withState(initialState),
  withComputed((state) => ({
    // Still needs someone: not posted since, and not waiting for a new slot.
    openFailures: computed(() =>
      state.failures().filter((f) => f.progress?.state !== 'published' && f.progress?.state !== 'waiting')
    ),
    counts: computed(() => {
      const counts = emptyCounts();
      for (const c of state.allContents()) counts[c.status]++;
      return counts;
    }),
    filtered: computed(() => {
      // Search comes from the top-level `search` signal (the redesign's search box), NOT
      // `filters.search` — the popover only contributes platform/type/date.
      const status = state.activeStatus();
      const term = state.search().trim().toLowerCase();
      const f = state.filters();
      return state.allContents().filter((c) => {
        if (status && c.status !== status) return false;
        if (term) {
          const inTitle = c.title.toLowerCase().includes(term);
          const inTags = c.tags.some((t) => t.toLowerCase().includes(term));
          if (!inTitle && !inTags) return false;
        }
        if (f.platform && c.primaryPlatform !== f.platform && !c.targetPlatforms.includes(f.platform))
          return false;
        if (f.contentType && c.contentType !== f.contentType) return false;
        if (f.dateFrom && c.createdAt < f.dateFrom) return false;
        if (f.dateTo && c.createdAt > f.dateTo) return false;
        return true;
      });
    }),
  })),
  withComputed((state) => ({
    /** Platforms each post failed on, by content id. */
    failedOn: computed(() => {
      const byContent = new Map<string, Platform[]>();
      for (const f of state.openFailures())
        byContent.set(f.contentId, [...(byContent.get(f.contentId) ?? []), f.publish.platform]);
      return byContent;
    }),
    // board columns, grouped from the filtered set
    byStatus: computed(() => {
      const groups = ALL_STATUSES.reduce(
        (acc, s) => ((acc[s] = [] as Content[]), acc),
        {} as Record<ContentStatus, Content[]>
      );
      for (const c of state.filtered()) groups[c.status].push(c);
      return groups;
    }),
  })),
  withMethods((store) => {
    const contentService = inject(ContentService);
    const publishProgress = inject(PublishProgressService);

    // The redesign's single fetch: pull the whole pipeline, render/filter client-side.
    const loadAll = rxMethod<void>(
      pipe(
        tap(() => patchState(store, { loading: true, error: null })),
        switchMap(() =>
          contentService.list({}, 1, LOAD_ALL_PAGE_SIZE).pipe(
            tapResponse({
              next: (result) =>
                patchState(store, { allContents: result.items, loading: false }),
              error: (err: Error) => patchState(store, { loading: false, error: err.message }),
            })
          )
        )
      )
    );

    const fetchFailures = rxMethod<{ keepEnded: boolean }>(
      pipe(
        switchMap(({ keepEnded }) =>
          contentService.getPublishFailures().pipe(
            tapResponse({
              next: (loaded) => {
                const kept = store.failures().filter((f) => {
                  const state = f.progress?.state;
                  if (state === 'publishing') return true;
                  if (!keepEnded) return false;
                  const listed = loaded.find((l) => samePost(l, f));
                  if (state === 'unconfirmed') return !!listed && !listed.publish.isPosting && sameAttempt(listed, f);
                  // The server leaves out a post that is waiting, so if it lists one, that failure is newer.
                  return state === 'published' || (state === 'waiting' && !listed);
                });
                const added = loaded.filter((f) => !kept.some((k) => samePost(k, f)));
                const failures = [...kept, ...added].sort((a, b) =>
                  (b.publish.publishedAt ?? '').localeCompare(a.publish.publishedAt ?? '')
                );
                patchState(store, { failures, failuresUnknown: false });

                // Someone else is sending these: another tab, the publish window, or the schedule.
                for (const f of added.filter((a) => a.publish.isPosting)) {
                  setProgress(f, { state: 'publishing', message: 'PBA is posting it now.' });
                  follow(f, publishProgress.watch(f.contentId, f.publish.platform, null));
                }
              },
              error: () => patchState(store, { failuresUnknown: true }),
            })
          )
        )
      )
    );

    function setProgress(failure: FailedPost, progress: PublishProgress): void {
      patchState(store, {
        failures: store.failures().map((f) => (samePost(f, failure) ? { ...f, progress } : f)),
      });
    }

    /** Runs on even if the page is left, so coming back shows how it ended. */
    function follow(failure: FailedPost, progress$: Observable<PublishProgress>): void {
      progress$.subscribe((progress) => {
        setProgress(failure, progress);
        if (progress.state === 'published') refreshWhenQuiet(failure.contentId);
      });
    }

    /** Once a post is out PBA sends it to its other platforms, and one of those can fail. */
    function refreshWhenQuiet(contentId: string): void {
      publishProgress.whenQuiet(contentId).subscribe(() => {
        loadAll();
        fetchFailures({ keepEnded: true });
      });
    }

    /** Map a legal (current -> target) status move to its ContentService endpoint. */
    function endpointFor(
      current: ContentStatus,
      target: ContentStatus,
      id: string
    ): ReturnType<ContentService['approve']> | null {
      if (current === ContentStatus.Idea && target === ContentStatus.Draft)
        return contentService.draft(id, { action: 'draft' });
      if (current === ContentStatus.Draft && target === ContentStatus.Review)
        return contentService.submitForReview(id);
      if (current === ContentStatus.Draft && target === ContentStatus.Approved)
        return contentService.approve(id);
      if (current === ContentStatus.Review && target === ContentStatus.Approved)
        return contentService.approve(id);
      if (current === ContentStatus.Review && target === ContentStatus.Draft)
        return contentService.requestChanges(id);
      if (current === ContentStatus.Approved && target === ContentStatus.Published)
        return contentService.publish(id);
      if (current === ContentStatus.Scheduled && target === ContentStatus.Approved)
        return contentService.unschedule(id);
      if (current === ContentStatus.Scheduled && target === ContentStatus.Published)
        return contentService.publish(id);
      if (current === ContentStatus.Published && target === ContentStatus.Approved)
        return contentService.unpublish(id);
      return null;
    }

    function patchStatus(id: string, status: ContentStatus): void {
      patchState(store, {
        allContents: store.allContents().map((c) => (c.id === id ? { ...c, status } : c)),
      });
    }

    return {
      loadAll,
      loadFailures: (): void => void fetchFailures({ keepEnded: false }),
      retryFailure: (failure: FailedPost): void =>
        follow(failure, publishProgress.retry(failure.contentId, failure.publish.platform)),

      setActiveStatus(status: ContentStatus | null): void {
        patchState(store, { activeStatus: store.activeStatus() === status ? null : status });
      },
      setSearch(term: string): void {
        patchState(store, { search: term });
      },
      setView(mode: 'board' | 'grid' | 'table'): void {
        patchState(store, { viewMode: mode });
      },

      /**
       * Dispatch a status change through the legal state-machine endpoint (NOT a raw update —
       * UpdateContentRequest has no status field). Optimistically patches only `status`, reloads
       * the affected record on success for the authoritative updatedAt, rolls back on error.
       * Approved -> Scheduled is a no-op here: scheduling needs a date, so the caller opens the
       * schedule dialog and calls ContentService.schedule directly.
       */
      transition(id: string, target: ContentStatus): void {
        const record = store.allContents().find((c) => c.id === id);
        if (!record) return;
        const current = record.status;

        if (current === ContentStatus.Approved && target === ContentStatus.Scheduled) return;

        const restore =
          current === ContentStatus.Archived; // Archived -> any restored status uses restore()
        const legal = restore || LEGAL_TRANSITIONS[current].includes(target);
        if (!legal) {
          patchState(store, { error: `Cannot move ${current} to ${target}.` });
          return;
        }

        const call = restore ? contentService.restore(id) : endpointFor(current, target, id);
        if (!call) {
          patchState(store, { error: `No transition endpoint for ${current} -> ${target}.` });
          return;
        }

        patchStatus(id, target); // optimistic: status only, keep updatedAt
        call.subscribe({
          next: () => {
            contentService.get(id).subscribe({
              next: (detail) =>
                patchState(store, {
                  allContents: store
                    .allContents()
                    .map((c) =>
                      c.id === id ? { ...c, status: detail.status, updatedAt: detail.updatedAt } : c
                    ),
                }),
              error: () => {
                /* status already applied optimistically; ignore reload failure */
              },
            });
          },
          error: (err: Error) => {
            patchStatus(id, current); // rollback
            patchState(store, { error: err.message });
          },
        });
      },

      /** Merge popover filters (platform/type/date) into the client-side `filtered()` set. */
      setFilter<K extends keyof ContentFilterState>(key: K, value: ContentFilterState[K]): void {
        patchState(store, { filters: { ...store.filters(), [key]: value } });
      },

      deleteContent(id: string): void {
        contentService.delete(id).subscribe({
          next: () => loadAll(),
          error: (err: Error) => patchState(store, { error: err.message }),
        });
      },
    };
  })
);
