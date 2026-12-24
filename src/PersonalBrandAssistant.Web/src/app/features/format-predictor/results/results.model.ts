/** The format predictor's results page, as GET /api/format-predictor/results returns it. Every rate is ours,
 *  computed from our own readings: none is a YouTube figure. */

export type FormatLength = 'LikelyShort' | 'Long' | 'Either';
export type RatingStatus = 'Proposed' | 'ConfirmedByOwner';
export type LabelCheckGate = 'NotOnRealData' | 'InsufficientAnswers' | 'Passed' | 'Failed';
export type VerdictKind = 'Named' | 'CannotTell' | 'NoGoodBet';
export type NoBestFormatReason =
  | 'NotHeadlineView' | 'NotDefaultEpoch' | 'TooFewFormats' | 'NoDetectableDifference' | 'NotClearlyAhead'
  | 'WinsOnlyOnMissingResults';

export interface Exclusion { reason: string; count: number; }

export interface Rate {
  estimate: number;
  low: number;
  high: number;
  rawShare: number | null;
  n: number;
  successes: number;
  failures: number;
  quitters: number;
  quitterSuccesses: number;
  exclusions: Exclusion[];
  pooled: boolean;
  source: 'ours';
}

/** Headline: late readings counted. Optimistic: quitters left out. Worst case: missing results counted as failures. */
export interface ThreeWays { headline: Rate; optimistic: Rate; worstCase: Rate; }

export interface EpochOption { startedOn: string | null; resolved: number; isDefault: boolean; }

export interface OutcomeCounts {
  success: number;
  failure: number;
  missing: number;
  poorlyWatched: number;
  crossedViewCountChange: number;
  overdue: number;
  stillRunning: number;
}

export interface MissingByVideos { one: number; two: number; threeOrMore: number; }

export interface FunnelCounts {
  found: number;
  overSubscriberCap: number;
  subscribersHidden: number;
  ageUndeterminable: number;
  tooOld: number;
  formatFull: number;
  evaluationFailed: number;
  unclassified: number;
  vanishedBeforeEvaluation: number;
  waitingForEvaluation: number;
  enrolled: number;
  outcomes: OutcomeCounts;
  quitters: number;
  missingByWindowVideos: MissingByVideos;
  uploadsAtEnrolmentUnknown: number;
  readingsWithoutLevel: number;
}

export interface FormatFunnel { formatId: string; key: string; counts: FunnelCounts; }
export interface Funnel { overall: FunnelCounts; byFormat: FormatFunnel[]; }

export interface FormatRow {
  formatId: string;
  key: string;
  name: string;
  expectedLength: FormatLength;
  isActive: boolean;
  aiFeasibility: number;
  workPerVideo: number;
  ratingStatus: RatingStatus;
  rates: ThreeWays;
  chanceAboveB0: number;
  chanceBest: number | null;
  channelsToSettle: number;
  medianAgeAtEnrolmentDays: number | null;
  sentence: string;
}

export interface SpreadTest { statistic: number; p: number; runs: number; skipped: boolean; detected: boolean; alpha: number; }

export interface Verdict {
  kind: VerdictKind;
  bestFormatId: string | null;
  bestFormatName: string | null;
  reason: NoBestFormatReason | null;
  leaderProbability: number;
  worstCaseLeaderProbability: number;
  noGoodBet: boolean;
  goodBetThreshold: number;
  sentence: string;
}

export interface ChangeOurMinds { failuresToLoseName: number | null; channelsToCompareTwo: number | null; notes: string[]; }

export interface SplitRow { label: string; rate: Rate; }
export interface Split { name: string; description: string; rows: SplitRow[]; }

export interface LabelAgreementRow {
  formatId: string;
  key: string;
  same: number;
  other: number;
  mixed: number;
  none: number;
  tooFewLabels: number;
  agreement: number | null;
}

export interface LabelledRateRow { formatId: string; key: string; name: string; headline: Rate; }

export interface LabelledView {
  shown: boolean;
  withheldReason: string | null;
  labellerVersion: string;
  gate: LabelCheckGate | null;
  caveat: string;
  agreement: LabelAgreementRow[];
  rows: LabelledRateRow[];
}

export interface FormatPredictorResults {
  wording: string;
  synthetic: boolean;
  level: number;
  isHeadlineView: boolean;
  epoch: string | null;
  epochs: EpochOption[];
  levels: number[];
  funnel: Funnel;
  b0: ThreeWays;
  formats: FormatRow[];
  spread: SpreadTest;
  verdict: Verdict;
  changeOurMinds: ChangeOurMinds;
  splits: Split[];
  labelled: LabelledView;
  retentionNote: string;
  limits: string[];
  computedAt: string;
}

export interface ResultsQuery { level?: number; epoch?: string | null; }
