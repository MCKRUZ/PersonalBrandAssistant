import { EpochOption, FormatLength, Rate } from './results.model';

/** A share as a whole percent; under 1% keeps one decimal so a small rate never reads as 0%. */
export function pct(share: number): string {
  const value = share * 100;
  if (value > 0 && value < 1) {
    return `${value.toFixed(1)}%`;
  }
  return `${Math.round(value)}%`;
}

export function views(level: number): string {
  return level.toLocaleString('en-US');
}

export function range(rate: Rate): string {
  return `${pct(rate.low)} to ${pct(rate.high)}`;
}

/** A rate with everything behind it: estimate, range, channels and failures. No channels means no figure at all. */
export function rateLine(rate: Rate): string {
  if (rate.n === 0) {
    return 'no result yet (0 channels)';
  }
  return `${pct(rate.estimate)} (${range(rate)}) from ${rate.n} channels, ${rate.failures} failed`;
}

/** What a rate leaves out of its channels, by reason; only reasons that left something out are named. */
export function leftOut(rate: Rate): string {
  const parts = rate.exclusions.filter(e => e.count > 0).map(e => `${e.count} ${e.reason.toLowerCase()}`);
  return parts.length ? `Left out: ${parts.join(', ')}.` : 'Nothing left out.';
}

export const LENGTH_TEXT: Record<FormatLength, string> = {
  LikelyShort: 'Shorts',
  Long: 'Long videos',
  Either: 'Either length',
};

export function epochLabel(epoch: EpochOption, firstBoundary: string | null): string {
  const when = epoch.startedOn ? `Since ${epoch.startedOn}` : `Before ${firstBoundary ?? 'the first change'}`;
  return `${when} (${epoch.resolved} with results)`;
}

/** The right end of every range bar on the page: the widest upper bound, rounded up to the next 10 points. */
export function barScale(highs: number[]): number {
  const top = Math.max(0.1, ...highs);
  return Math.min(1, Math.ceil(top * 10) / 10);
}

/** Left offset and width of [low, high] on a 0..scale axis, as CSS percentages. */
export function barSpan(low: number, high: number, scale: number): { left: string; width: string } {
  const clamp = (v: number) => Math.max(0, Math.min(1, v / scale));
  const left = clamp(low);
  return { left: `${left * 100}%`, width: `${Math.max(0.5, (clamp(high) - left) * 100)}%` };
}
