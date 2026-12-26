import {
  FormatPredictorModels, FreezeFacts, FreezeGate, GainFigure, LevelFigures, ModelKind, ModelVerdict, OwnerTable, RangedValue,
} from './models.model';

/** Test builders for the Models section, one per stage. Hand-made sample figures, never real data. */

const LEFT_OUT = [
  { feature: 'Made for kids and category', reason: 'YouTube metadata we delete within 30 days.' },
  { feature: 'Subscribers at enrolment', reason: 'Deleted when the channel vanishes.' },
  { feature: 'Videos posted after enrolment', reason: 'Driven by the outcome (Q34).' },
  { feature: 'Day-14 readings', reason: 'They are the outcome itself.' },
];

const FORMATS = [
  { formatId: 'f1', key: 'ALPHA', name: 'Alpha explainers', training: 24, test: 11 },
  { formatId: 'f2', key: 'BETA', name: 'Beta stories', training: 9, test: 30 },
];

export function ranged(value: number, low: number, high: number): RangedValue {
  return { value, low, high };
}

export function gain(candidate: ModelKind, comparison: ModelKind, g: RangedValue, channels = 900): GainFigure {
  return { candidate, comparison, gain: g, channels };
}

export function gate(overrides: Partial<FreezeGate> = {}): FreezeGate {
  return {
    trainingChannels: 412, trainingNeeded: 600, successes: 31, successesNeeded: 20, withEarlyVideo: 380, withUsableLabel: 350,
    labelShare: 350 / 380, labelShareNeeded: 0.8, labelGateApplies: true, block: 'TooFewChannels', ...overrides,
  };
}

export function freezeFacts(overrides: Partial<FreezeFacts> = {}): FreezeFacts {
  return {
    frozenAt: '2027-06-01T03:00:00+00:00', trainingChannels: 640, acceptedLabellerVersions: ['v2', 'v3'], slotsPerFormat: 50,
    testCloseBy: '2027-12-07T03:00:00+00:00', closeAt: '2027-11-02T03:00:00+00:00', closeReason: 'SlotsFull', closed: true,
    scoreAt: '2028-01-26T03:00:00+00:00', testChannels: 1350, testFinished: 1200, rangeTail: 0.005, ...overrides,
  };
}

export function levelFigures(level: number, overrides: Partial<LevelFigures> = {}): LevelFigures {
  const gains = [
    gain('A', 'B1', ranged(0.0041, 0.0012, 0.0071)), gain('A', 'A0', ranged(0.0022, 0.0003, 0.0040)),
    gain('B', 'A', ranged(0.0090, 0.0050, 0.0130)), gain('B', 'B1', ranged(0.0131, 0.0080, 0.0180)),
    gain('A0', 'B1', ranged(0.0019, -0.0004, 0.0042)),
  ];
  const kinds: ModelKind[] = ['B1', 'A0', 'A', 'B'];
  return {
    level, channels: 900,
    brier: kinds.map((model, i) => ({ model, score: ranged(0.09 - i * 0.002, 0.08 - i * 0.002, 0.10 - i * 0.002) })),
    gains,
    calibration: kinds.map(model => ({
      model, meanPredicted: 0.12, observed: ranged(0.118, 0.098, 0.139),
      bins: [0.04, 0.08, 0.11, 0.15, 0.22].map(p => ({ predicted: p, observed: p + 0.01, channels: 180 })),
    })),
    splits: [
      { split: 'Shorts', channels: 300, gains: gains.slice(0, 2) },
      { split: 'Long', channels: 520, gains },
      { split: 'Unknown', channels: 0, gains: [] },
    ],
    worstCase: gains.slice(0, 2), worstCaseChannels: 1010, ...overrides,
  };
}

export function verdict(overrides: Partial<ModelVerdict> = {}): ModelVerdict {
  return {
    modelA: 'Ships', modelB: 'DidNotBeat',
    sentenceA: 'Model A beat B1 and the format-only model. We use Model A.',
    sentenceB: 'Model B did not beat the models before it. The condition that failed: B did not beat A. A test of this size misses a moderate effect about 6 times in 10.',
    scoredAt: '2028-01-26T04:00:00+00:00',
    figures: {
      headlineLevel: 10000, rangeTail: 0.005, levels: [levelFigures(1000), levelFigures(10000), levelFigures(100000)],
      modelAFailed: null, modelBFailed: 'B did not beat A',
      counts: {
        testChannels: 1350, scored: 900, missingResult: 110, poorlyWatched: 40, crossedChange: 30, laterEpoch: 0,
        missingPrediction: 5, labelsLeftOut: 12, minimumScored: 400,
      },
      viewCountEpochs: [],
    },
    source: 'ours', ...overrides,
  };
}

export function owner(overrides: Partial<OwnerTable> = {}): OwnerTable {
  const row = (formatId: string, name: string, long: number, shorts: number) => ({
    formatId, key: name.toUpperCase(), name, long: { estimate: long, low: long - 0.02, high: long + 0.03 },
    shorts: { estimate: shorts, low: shorts - 0.02, high: shorts + 0.03 }, trainingChannels: 24, aiFeasibility: 4, workPerVideo: 2,
    source: 'ours' as const,
  });
  return {
    nearCount: 212, extrapolation: false, refits: 200,
    note: '212 training channels started like this (at most 3 uploads and 14 days old).',
    rows: [row('f2', 'Beta stories', 0.061, 0.034), row('f1', 'Alpha explainers', 0.142, 0.083)], ...overrides,
  };
}

const LEVELS_BEFORE = [
  { level: 1000, fitted: false, successes: 240, note: null },
  { level: 10000, fitted: false, successes: 31, note: null },
  { level: 100000, fitted: false, successes: 3, note: 'Too few successes to fit.' },
];
const LEVELS_AFTER = [
  { level: 1000, fitted: true, successes: 260, note: null },
  { level: 10000, fitted: true, successes: 41, note: null },
  { level: 100000, fitted: false, successes: null, note: 'Too few successes to fit.' },
];

function base(overrides: Partial<FormatPredictorModels>): FormatPredictorModels {
  return {
    synthetic: true, stage: 'Collecting', headline: 'Waiting for 188 more finished training channels (412 of 600).', inUse: 'B1',
    headlineLevel: 10000, gate: gate(), freeze: null, verdict: null, owner: null, formats: FORMATS, levels: LEVELS_BEFORE,
    leftOut: LEFT_OUT, computedAt: '2027-05-01T03:00:00+00:00', source: 'ours', ...overrides,
  };
}

export const collecting = (o: Partial<FormatPredictorModels> = {}) => base(o);

export const blocked = (o: Partial<FormatPredictorModels> = {}) => base({
  synthetic: false, stage: 'Blocked',
  headline: 'Blocked: 79.6% of training channels with an early video have a usable label; 80% needed.',
  gate: gate({ trainingChannels: 640, withEarlyVideo: 1000, withUsableLabel: 796, labelShare: 0.796, block: 'TooFewLabels' }), ...o,
});

export const notApproved = () => base({
  synthetic: false, stage: 'NotApproved', headline: 'Live data needs derived-metrics approval, so nothing is modelled yet.',
  gate: null, formats: [], levels: [],
});

export const frozen = (o: Partial<FormatPredictorModels> = {}) => base({
  stage: 'Frozen', headline: 'Frozen on 2027-06-01. 1200 of 1350 test channels have finished. Scoring on 2028-01-26.',
  gate: null, freeze: freezeFacts(), levels: LEVELS_AFTER, ...o,
});

export const frozenOpen = () => frozen({
  headline: 'Frozen on 2027-06-01. 300 of 900 test channels have finished. Scoring on 2028-03-01 at the latest.',
  freeze: freezeFacts({ closed: false, closeAt: '2027-12-07T03:00:00+00:00', scoreAt: '2028-03-01T03:00:00+00:00', testChannels: 900, testFinished: 300 }),
});

export const scoredShips = (o: Partial<FormatPredictorModels> = {}) => frozen({
  stage: 'Scored', headline: verdict().sentenceA, inUse: 'Model A', verdict: verdict(), owner: owner(), ...o,
});

export const scoredB1 = () => frozen({
  stage: 'Scored', headline: 'Model A did not beat B1. We use B1.',
  verdict: verdict({ modelA: 'DidNotBeat', sentenceA: 'Model A did not beat B1. We use B1. The condition that failed: A did not beat B1.' }),
});

/** Scored with no channel at all: the verdict is "not enough data" and every gains list is empty. */
export const notEnough = () => {
  const empty = (level: number) => levelFigures(level, {
    channels: 0, brier: [], gains: [], calibration: [], splits: [], worstCase: [], worstCaseChannels: 0,
  });
  const v = verdict({ modelA: 'NotEnoughData', modelB: 'NotEnoughData',
    sentenceA: 'Not enough data: 0 scored channels, 400 needed. B1 stays in use. Testing again needs more slots and a new plan.',
    sentenceB: 'Not enough data: 0 scored channels, 400 needed. B1 stays in use. Testing again needs more slots and a new plan.' });
  return frozen({
    stage: 'Scored', headline: v.sentenceA, verdict: {
      ...v, figures: { ...v.figures, levels: [empty(10000)], counts: { ...v.figures.counts, scored: 0 } },
    },
  });
};
