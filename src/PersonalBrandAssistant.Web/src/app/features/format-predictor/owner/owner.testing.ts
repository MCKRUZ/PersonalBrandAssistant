import { FormatRow } from '../results/results.model';
import {
  OwnerChannel, OwnerChannels, OwnerEnding, OwnerPrediction, OwnerPredictionKind, OwnerScore, ShortGuessCheck,
} from './owner.model';

/** Test data for the "Your channels" section, shaped as the API sends it. Synthetic: no real channel. */
export const LEVELS = [1000, 10000, 100000];

const odds: Record<'B1' | 'B0' | 'A', [number, number, number][]> = {
  B1: [[0.41, 0.28, 0.55], [0.18, 0.09, 0.3], [0.03, 0.004, 0.09]],
  B0: [[0.33, 0.29, 0.37], [0.12, 0.1, 0.15], [0.02, 0.01, 0.03]],
  A: [[0.45, 0.3, 0.6], [0.21, 0.12, 0.33], [0.04, 0.01, 0.1]],
};

function score(ending: OwnerEnding, p: number, stopped = false): OwnerScore {
  const scored = ending === 'Success' || ending === 'Failure' || ending === 'NeverStarted';
  const reached = scored ? ending === 'Success' : null;
  return {
    ending, scored, reached, brier: scored ? (p - (reached ? 1 : 0)) ** 2 : null, worstCaseBrier: reached ? (p - 1) ** 2 : p ** 2,
    stoppedPosting: stopped, scoredAt: '2027-02-20T06:10:00Z',
  };
}

export function predictions(kinds: OwnerPredictionKind[], endings?: OwnerEnding[], stopped = false): OwnerPrediction[] {
  return kinds.flatMap(kind => LEVELS.map((level, i) => {
    const [probability, low, high] = odds[kind][i];
    return {
      id: `${kind}-${level}`, kind, level, probability, low, high, channels: kind === 'B0' ? 611 : 46,
      successes: kind === 'A' ? null : 19, failures: kind === 'A' ? null : 27, epoch: null, predictedAt: '2026-12-04T09:00:00Z',
      score: endings ? score(endings[i], probability, stopped) : null,
    };
  }));
}

export function channel(over: Partial<OwnerChannel> = {}): OwnerChannel {
  return {
    id: 'row-1', channelId: 'FIXTURE_UCowner1', formatId: 'fmt-reddit', formatName: 'Reddit story narration', plannedLength: 'Long',
    registeredAt: '2027-03-02T09:00:00Z', dayCount: 23, dueAt: '2027-05-19T09:00:00Z', status: 'Enrolled',
    predictions: predictions(['B1', 'B0']), channelNotes: [], lastReadAt: '2027-03-25T06:10:00Z', videoDays: [3, 9, 16, 21], observationDays: 60,
    ...over,
  };
}

export function owner(over: Partial<OwnerChannels> = {}): OwnerChannels {
  return {
    synthetic: true, channels: [], summary: null, steps: [], notes: ['Predictions are locked at registration.', 'One channel is one yes or no.'],
    now: '2027-03-25T12:00:00Z', headlineLevel: 10000, source: 'ours',
    registerNote: 'Your 60 days start now. A video posted late still counts, but the days before it are lost.', ...over,
  };
}

export function format(id: string, name: string, isActive = true): FormatRow {
  return { formatId: id, name, isActive } as FormatRow;
}

export const FORMATS: FormatRow[] = [
  format('fmt-reddit', 'Reddit story narration'), format('fmt-sleep', 'Sleep story'), format('fmt-old', 'Retired format', false),
];

export function shortGuess(): ShortGuessCheck {
  return {
    maxSeconds: 180, from: '2019-01-01', to: '2027-03-25', uploads: 412, uploadsCapped: false, reported: 200, noAnalyticsRow: 3,
    counts: { shortsGuessedShort: 131, longGuessedShort: 6, shortsGuessedLong: 4, longGuessedLong: 52 },
    guessedShort: { videos: 137, wrong: 6, share: 0.044, low: 0.019, high: 0.086 },
    guessedLong: { videos: 56, wrong: 4, share: 0.071, low: 0.025, high: 0.16 },
    liveStreams: 3, stories: 0, unspecified: 2, noLength: 2, limits: ['One channel only.'], computedAt: '2027-03-25T12:00:00Z',
  };
}
