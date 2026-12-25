/** The Models section (slice 7 plan 6), as GET /api/format-predictor/models serves it. Every figure is our own
 *  derived value (source "ours"), never a YouTube figure. */

export type ModelsStage = 'NotApproved' | 'Collecting' | 'Blocked' | 'Frozen' | 'Scored';
export type ModelKind = 'B1' | 'A0' | 'A' | 'B';
export type ModelVerdictKind = 'Ships' | 'DidNotBeat' | 'NotEnoughData';
export type FreezeBlock = 'None' | 'TooFewChannels' | 'TooFewSuccesses' | 'TooFewLabels';
export type TestCloseReason = 'SlotsFull' | 'CloseByReached';

/** Gates 1 and 2 before the freeze. labelGateApplies is false on synthetic data, which is exempt. */
export interface FreezeGate {
  trainingChannels: number;
  trainingNeeded: number;
  successes: number;
  successesNeeded: number;
  withEarlyVideo: number;
  withUsableLabel: number;
  labelShare: number | null;
  labelShareNeeded: number;
  labelGateApplies: boolean;
  block: FreezeBlock;
}

export interface FreezeFacts {
  frozenAt: string;
  trainingChannels: number;
  acceptedLabellerVersions: string[];
  slotsPerFormat: number;
  testCloseBy: string;
  closeAt: string;
  closeReason: TestCloseReason;
  closed: boolean;
  scoreAt: string;
  testChannels: number;
  testFinished: number;
  rangeTail: number;
}

export interface RangedValue {
  value: number;
  low: number;
  high: number;
}

/** Candidate's paired Brier gain over comparison: above zero means the candidate predicted better. */
export interface GainFigure {
  candidate: ModelKind;
  comparison: ModelKind;
  gain: RangedValue;
  channels: number;
}

export interface BrierFigure {
  model: ModelKind;
  score: RangedValue;
}

export interface CalibrationBin {
  predicted: number;
  observed: number;
  channels: number;
}

export interface CalibrationFigure {
  model: ModelKind;
  meanPredicted: number;
  observed: RangedValue;
  bins: CalibrationBin[];
}

export interface SplitFigure {
  split: string;
  channels: number;
  gains: GainFigure[];
}

export interface LevelFigures {
  level: number;
  channels: number;
  brier: BrierFigure[];
  gains: GainFigure[];
  calibration: CalibrationFigure[];
  splits: SplitFigure[];
  worstCase: GainFigure[];
  worstCaseChannels: number;
}

export interface VerdictCounts {
  testChannels: number;
  scored: number;
  missingResult: number;
  poorlyWatched: number;
  crossedChange: number;
  laterEpoch: number;
  missingPrediction: number;
  labelsLeftOut: number;
  minimumScored: number;
}

export interface VerdictFigures {
  headlineLevel: number;
  rangeTail: number;
  levels: LevelFigures[];
  modelAFailed: string | null;
  modelBFailed: string | null;
  counts: VerdictCounts;
  viewCountEpochs: string[];
}

export interface ModelVerdict {
  modelA: ModelVerdictKind;
  modelB: ModelVerdictKind;
  sentenceA: string;
  sentenceB: string;
  scoredAt: string;
  figures: VerdictFigures;
  source: 'ours';
}

/** A chance with its 90% range from refits made at the freeze. */
export interface OwnerRange {
  estimate: number;
  low: number;
  high: number;
}

export interface OwnerRow {
  formatId: string;
  key: string;
  name: string;
  long: OwnerRange;
  shorts: OwnerRange;
  trainingChannels: number;
  aiFeasibility: number;
  workPerVideo: number;
  source: 'ours';
}

export interface OwnerTable {
  nearCount: number;
  extrapolation: boolean;
  refits: number;
  note: string;
  rows: OwnerRow[];
}

export interface ModelFormatCount {
  formatId: string;
  key: string;
  name: string;
  training: number;
  test: number;
}

/** Before the freeze successes is the count so far; after it, null for a level too thin to fit. */
export interface LevelFit {
  level: number;
  fitted: boolean;
  successes: number | null;
  note: string | null;
}

export interface LeftOutFeature {
  feature: string;
  reason: string;
}

export interface FormatPredictorModels {
  synthetic: boolean;
  stage: ModelsStage;
  headline: string;
  inUse: 'Model A' | 'B1';
  headlineLevel: number;
  gate: FreezeGate | null;
  freeze: FreezeFacts | null;
  verdict: ModelVerdict | null;
  owner: OwnerTable | null;
  formats: ModelFormatCount[];
  levels: LevelFit[];
  leftOut: LeftOutFeature[];
  computedAt: string;
  source: 'ours';
}
