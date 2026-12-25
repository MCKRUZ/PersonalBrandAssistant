import { GainFigure, LevelFigures, ModelKind, RangedValue, VerdictFigures } from './models.model';

/** What each model is, in the words the page uses. */
export const MODEL_TEXT: Record<ModelKind, string> = {
  B1: 'format alone, as in the format table',
  A0: 'format alone, fitted the same way as Model A',
  A: 'format, pace at enrolment, and the length and story type of its first videos (up to day 21)',
  B: 'Model A plus whether its early videos reached 1,000 and 10,000 views by their day 7',
};

/** The backend's display range for Brier scores and observed rates: a 2.5% tail each side. */
export const DISPLAY_RANGE = '95%';

const SHIP_A = ['A:B1', 'A:A0'];
const SHIP_B_A = 'B:A';
const SHIP_B_B1 = 'B:B1';

/** A share with one decimal, rounded down, so a share just under a bar never reads as the bar itself. */
export function shareText(share: number): string {
  const value = Math.floor(share * 1000) / 10;
  return `${Number.isInteger(value) ? value : value.toFixed(1)}%`;
}

/** A chance: one decimal under 25%, where small differences between formats matter; whole points above. */
export function chanceText(share: number): string {
  const value = share * 100;
  return `${value < 25 ? value.toFixed(1) : Math.round(value)}%`;
}

/** A Brier gain: signed, four decimals, since the gains that matter are under 0.01. One that rounds to zero has no
 *  sign, so a hair below zero never reads as "-0.0000". */
export function gainText(v: number): string {
  const text = Math.abs(v).toFixed(4);
  if (Number(text) === 0) {
    return text;
  }
  return `${v > 0 ? '+' : '-'}${text}`;
}

export function rangedGain(r: RangedValue): string {
  return `${gainText(r.low)} to ${gainText(r.high)}`;
}

/** The two-sided range a one-sided tail gives: a 0.005 tail is a 99% range. */
export function tailRange(tail: number): string {
  return `${Number((100 - 200 * tail).toFixed(1))}%`;
}

export function comparisonText(g: Pick<GainFigure, 'candidate' | 'comparison'>): string {
  return `${modelName(g.candidate)} vs ${modelName(g.comparison)}`;
}

export function modelName(kind: ModelKind): string {
  return kind === 'A' || kind === 'B' ? `Model ${kind}` : kind;
}

/**
 * Which verdict a comparison decided, read the way the ship rule reads it: nothing is decided below the minimum
 * scored; Model B is judged against B1 only while B1 is in use, so once Model A ships, B against B1 is reported only.
 * A0 against B1 is never a ship condition (Q39).
 */
export function gainRole(g: Pick<GainFigure, 'candidate' | 'comparison'>, f: VerdictFigures): string {
  if (f.counts.scored < f.counts.minimumScored) {
    return 'not used: too few scored';
  }
  const key = `${g.candidate}:${g.comparison}`;
  if (SHIP_A.includes(key)) {
    return 'decides Model A';
  }
  const aShipped = f.modelAFailed === null;
  return key === SHIP_B_A || (key === SHIP_B_B1 && !aShipped) ? 'decides Model B' : 'reported only';
}

export function findGain(gains: GainFigure[], candidate: ModelKind, comparison: ModelKind): GainFigure | null {
  return gains.find(g => g.candidate === candidate && g.comparison === comparison) ?? null;
}

/** The calendar date as the server stored it, so a tile shows the same day as the server's sentence. */
export function dateOf(iso: string): string {
  return iso.slice(0, 10);
}

export function daysBetween(fromIso: string, toIso: string): number {
  return Math.round((Date.parse(toIso) - Date.parse(fromIso)) / 86_400_000);
}

/** The axis every range bar in one table shares: zero always on it, the widest range inside it. */
export function gainAxis(ranges: RangedValue[]): { lo: number; hi: number } {
  const lo = Math.min(0, ...ranges.map(r => r.low));
  const hi = Math.max(0, ...ranges.map(r => r.high));
  const pad = (hi - lo) * 0.05 || 0.001;
  return { lo: lo - pad, hi: hi + pad };
}

/** Where a value sits on an axis, as a CSS percentage. */
export function axisAt(v: number, axis: { lo: number; hi: number }): string {
  return `${((v - axis.lo) / (axis.hi - axis.lo)) * 100}%`;
}

/** The ship level first, then the rest from lowest to highest. */
export function levelsShipFirst(f: VerdictFigures): LevelFigures[] {
  const head = f.headlineLevel;
  return [...f.levels].sort((a, b) => (a.level === head ? -1 : b.level === head ? 1 : a.level - b.level));
}

/** The first sentence, for a drawer's one-line preview. */
export function firstSentence(text: string): string {
  const end = text.indexOf('. ');
  return end < 0 ? text : text.slice(0, end + 1);
}
