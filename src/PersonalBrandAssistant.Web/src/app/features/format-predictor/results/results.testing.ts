import { FormatPredictorResults, FormatRow, FunnelCounts, Rate, ThreeWays } from './results.model';

/** Test data only: a results page shaped exactly as the API sends it. */
export function rate(extra: Partial<Rate> = {}): Rate {
  return {
    estimate: 0.12, low: 0.08, high: 0.17, rawShare: 0.12, n: 50, successes: 6, failures: 44, quitters: 5,
    quitterSuccesses: 1, exclusions: [], pooled: true, source: 'ours', ...extra,
  };
}

export function ways(headline: Partial<Rate> = {}): ThreeWays {
  return { headline: rate(headline), optimistic: rate({ ...headline, n: 45 }), worstCase: rate({ ...headline, estimate: 0.1, n: 56 }) };
}

export function format(key: string, extra: Partial<FormatRow> = {}): FormatRow {
  return {
    formatId: `id-${key}`, key, name: key.toUpperCase(), expectedLength: 'Long', isActive: true, aiFeasibility: 4,
    workPerVideo: 2, ratingStatus: 'ConfirmedByOwner', rates: ways(), chanceAboveB0: 0.5, chanceBest: 0.2,
    channelsToSettle: 120, medianAgeAtEnrolmentDays: 9,
    sentence: `Our estimate: between 8% and 17% of channels like these reach 10,000 views, from 50 channels, 5 of which posted fewer than 3 videos.`,
    ...extra,
  };
}

export function counts(extra: Partial<FunnelCounts> = {}): FunnelCounts {
  return {
    found: 120, overSubscriberCap: 4, subscribersHidden: 6, ageUndeterminable: 0, tooOld: 3, formatFull: 7,
    evaluationFailed: 0, unclassified: 0, vanishedBeforeEvaluation: 0, waitingForEvaluation: 0, enrolled: 100,
    outcomes: { success: 12, failure: 70, missing: 8, poorlyWatched: 1, crossedViewCountChange: 0, overdue: 2, stillRunning: 7 },
    quitters: 9, missingByWindowVideos: { one: 2, two: 3, threeOrMore: 3 }, uploadsAtEnrolmentUnknown: 1, readingsWithoutLevel: 0,
    ...extra,
  };
}

export function results(extra: Partial<FormatPredictorResults> = {}): FormatPredictorResults {
  const formats = [format('alpha', { rates: ways({ estimate: 0.3, low: 0.2, high: 0.42 }) }), format('beta')];
  return {
    wording: 'Our estimate, from our own readings. Not a YouTube figure.',
    synthetic: true, level: 10000, isHeadlineView: true, epoch: '2026-11-16',
    epochs: [
      { startedOn: null, resolved: 0, isDefault: false },
      { startedOn: '2026-08-27', resolved: 10, isDefault: false },
      { startedOn: '2026-11-16', resolved: 90, isDefault: true },
    ],
    levels: [1000, 10000, 100000],
    funnel: { overall: counts(), byFormat: formats.map(f => ({ formatId: f.formatId, key: f.key, counts: counts() })) },
    b0: ways({ estimate: 0.15, low: 0.11, high: 0.2, n: 100 }),
    formats,
    spread: { statistic: 4.2, p: 0.03, runs: 500, skipped: false, detected: true, alpha: 0.1 },
    verdict: {
      kind: 'Named', bestFormatId: 'id-alpha', bestFormatName: 'ALPHA', reason: null, leaderProbability: 0.95,
      worstCaseLeaderProbability: 0.93, noGoodBet: false, goodBetThreshold: 0.1,
      sentence: 'ALPHA has the best odds: in 95% of our draws it beats every other format, and in 93% with missing results counted as failures.',
    },
    changeOurMinds: { failuresToLoseName: 6, channelsToCompareTwo: null, notes: ["Recomputed with the model's weights held fixed."] },
    splits: [{ name: 'Shorts and long videos, by format', description: 'By the length each format expects.', rows: [{ label: 'Long-video formats', rate: rate() }] }],
    labelled: { shown: false, withheldReason: 'No labels from labeller version v1 on this data yet.', labellerVersion: 'v1', gate: null, caveat: '', agreement: [], rows: [] },
    retentionNote: 'Derived figures are kept for 36 months under the approval.',
    limits: ['Discovery searches videos.', 'Rates are pooled over enrolment dates.', 'The formats at either end are pulled toward the middle by design.'],
    computedAt: '2027-01-08T20:00:00Z',
    ...extra,
  };
}
