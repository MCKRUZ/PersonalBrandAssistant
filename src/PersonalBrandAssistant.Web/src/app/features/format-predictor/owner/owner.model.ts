/** The "Your channels" section (slice 8): mirrors OwnerDtos.cs and ShortGuessCheckDtos.cs. Every figure is ours. */

export type OwnerPlannedLength = 'Long' | 'Shorts';
export type OwnerPredictionKind = 'B1' | 'B0' | 'A';
/** Success, Failure and NeverStarted (a failure with no video in the window) are scored; the rest can't be. */
export type OwnerEnding = 'Success' | 'Failure' | 'NeverStarted' | 'MissingReadings' | 'PoorlyWatched' | 'CrossedViewCountChange';

export interface OwnerScore {
  ending: OwnerEnding;
  scored: boolean;
  reached: boolean | null;
  brier: number | null;
  worstCaseBrier: number;
  stoppedPosting: boolean;
  scoredAt: string;
}

export interface OwnerPrediction {
  id: string;
  kind: OwnerPredictionKind;
  level: number;
  probability: number;
  low: number;
  high: number;
  channels: number;
  successes: number | null;
  failures: number | null;
  epoch: string | null;
  predictedAt: string;
  score: OwnerScore | null;
}

export interface OwnerNote { id: string; writtenAt: string; text: string; }

export interface OwnerChannel {
  id: string;
  channelId: string;
  formatId: string;
  formatName: string;
  plannedLength: OwnerPlannedLength;
  registeredAt: string;
  dayCount: number;
  dueAt: string;
  status: string;
  predictions: OwnerPrediction[];
  channelNotes: OwnerNote[];
  lastReadAt: string | null;
  videoDays: number[];
  /** The window locked at registration, in days. */
  observationDays: number;
}

export interface OwnerModelSummary {
  kind: OwnerPredictionKind;
  channels: number;
  averageBrier: number;
  b0AverageBrier: number;
  averageWorstCaseBrier: number;
}

export interface OwnerSummary { level: number; scoredChannels: number; models: OwnerModelSummary[]; sentence: string; }

export interface OwnerStep { step: string; ending: string; endedAt: string; }

export interface OwnerChannels {
  synthetic: boolean;
  channels: OwnerChannel[];
  summary: OwnerSummary | null;
  steps: OwnerStep[];
  notes: string[];
  now: string;
  headlineLevel: number;
  source: string;
  registerNote: string;
}

export interface OwnerRegistration { channelId: string; formatId: string; plannedLength: OwnerPlannedLength; }

export interface ShortGuessError { videos: number; wrong: number; share: number | null; low: number | null; high: number | null; }

export interface ShortGuessCheck {
  maxSeconds: number;
  from: string;
  to: string;
  uploads: number;
  uploadsCapped: boolean;
  reported: number;
  noAnalyticsRow: number;
  counts: { shortsGuessedShort: number; longGuessedShort: number; shortsGuessedLong: number; longGuessedLong: number };
  guessedShort: ShortGuessError;
  guessedLong: ShortGuessError;
  liveStreams: number;
  stories: number;
  unspecified: number;
  noLength: number;
  limits: string[];
  computedAt: string;
}
