import { HttpErrorResponse } from '@angular/common/http';
import { pct, views } from '../results/results-format';
import { OwnerChannel, OwnerEnding, OwnerPrediction, OwnerPredictionKind } from './owner.model';

export const KIND_TEXT: Record<OwnerPredictionKind, string> = {
  B1: 'This format (B1)',
  B0: 'All formats (B0)',
  A: 'Model A',
};

/** What each ending says, and its tone. NeverStarted is scored: a channel with no video in its window failed. */
export const ENDING_TEXT: Record<OwnerEnding, { text: string; tone: 'good' | 'bad' | 'warn' }> = {
  Success: { text: 'Reached it', tone: 'good' },
  Failure: { text: 'Fell short', tone: 'bad' },
  NeverStarted: { text: 'Never posted, scored as a miss', tone: 'bad' },
  MissingReadings: { text: 'Missing readings, not scored', tone: 'warn' },
  PoorlyWatched: { text: 'Too few checks, not scored', tone: 'warn' },
  CrossedViewCountChange: { text: 'Crossed a view-count change, not scored', tone: 'warn' },
};

export function chanceRange(p: Pick<OwnerPrediction, 'low' | 'high'>): string {
  return `${pct(p.low)} to ${pct(p.high)}`;
}

export function brierText(score: number): string {
  return score.toFixed(2);
}

export function find(channel: OwnerChannel, kind: OwnerPredictionKind, level: number): OwnerPrediction | null {
  return channel.predictions.find(p => p.kind === kind && p.level === level) ?? null;
}

/** The levels a channel was given odds at, lowest first. */
export function levelsOf(channel: OwnerChannel): number[] {
  return [...new Set(channel.predictions.map(p => p.level))].sort((a, b) => a - b);
}

/** One score per level is enough for the ending: every kind at a level shares the channel's one result. */
export function endingAt(channel: OwnerChannel, level: number) {
  return channel.predictions.find(p => p.level === level && p.score)?.score ?? null;
}

export function stoppedPosting(channel: OwnerChannel): boolean {
  return channel.predictions.some(p => p.score?.stoppedPosting);
}

export interface StandsLabel { text: string; tone: 'good' | 'bad' | 'warn' | '' }

/** Where a scored channel stands, as short labels: one per level, or one for all when every level ends the same way.
 *  "Stopped posting" is left off a channel that never posted, which never started. Empty before any level is scored. */
export function standsOf(channel: OwnerChannel): StandsLabel[] {
  const levels = levelsOf(channel);
  const ended = levels.flatMap(l => (endingAt(channel, l) ? [{ level: l, ending: endingAt(channel, l)!.ending }] : []));
  if (!ended.length) {
    return [];
  }
  const shared = ended.length === levels.length && ended.length > 1 && ended.every(e => e.ending === ended[0].ending);
  const labels: StandsLabel[] = shared
    ? [{ text: `Every level: ${ENDING_TEXT[ended[0].ending].text}`, tone: ENDING_TEXT[ended[0].ending].tone }]
    : ended.map(e => ({ text: `${views(e.level)}: ${ENDING_TEXT[e.ending].text}`, tone: ENDING_TEXT[e.ending].tone }));
  const neverPosted = ended.every(e => e.ending === 'NeverStarted');
  return stoppedPosting(channel) && !neverPosted ? [...labels, { text: 'Stopped posting', tone: 'warn' }] : labels;
}

/** The server's own words for a refused request: a list for a 400, one sentence for a 409. Anything else is generic,
 *  so no stack trace or internal message reaches the page. */
export function refusalsOf(e: HttpErrorResponse, fallback: string): string[] {
  if (e.status === 0) {
    return ['The server could not be reached.'];
  }
  if (e.status === 400 && Array.isArray(e.error) && e.error.every(x => typeof x === 'string')) {
    return e.error.length ? e.error : [fallback];
  }
  if ((e.status === 409 || e.status === 404) && typeof e.error === 'string' && e.error) {
    return [e.error];
  }
  return [fallback];
}
