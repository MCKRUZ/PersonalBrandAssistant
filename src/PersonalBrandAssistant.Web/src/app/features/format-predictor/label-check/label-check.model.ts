// Mirrors the API's hand-check DTOs (PBA.Application.Features.FormatPredictor.Dtos.LabelCheckDtos).
// Enums arrive as their names. Item replies never carry the LLM's answer: the check is blind.

export type DataSource = 'Unknown' | 'Fixture' | 'YouTubeApi';
export type LabelCheckGate = 'NotOnRealData' | 'InsufficientAnswers' | 'Passed' | 'Failed';
export type LabelCheckDropReason = 'TitleGone' | 'TitleChanged' | 'VideoDeleted';
export type StoryType = 'FictionalStory' | 'TrueStory' | 'ListOrRanking' | 'HowTo' | 'Explainer' | 'Compilation' | 'Other';

export const NONE_KEY = 'none';

/** Plain names for the story types. The labeller's prompt uses the code names; the page shows these. */
export const STORY_TYPE_NAMES: Record<StoryType, string> = {
  FictionalStory: 'Fictional story', TrueStory: 'True story', ListOrRanking: 'List or ranking', HowTo: 'How-to',
  Explainer: 'Explainer', Compilation: 'Compilation', Other: 'Other',
};

export function storyTypeName(type: StoryType | null): string {
  return type ? STORY_TYPE_NAMES[type] ?? type : 'None';
}

/** The precedence rule with each code name replaced by its plain name. */
export function plainRule(rule: string): string {
  return (Object.keys(STORY_TYPE_NAMES) as StoryType[]).reduce((r, t) => r.replace(new RegExp(`\\b${t}\\b`, 'g'), STORY_TYPE_NAMES[t]), rule);
}

export interface LabelCheckSample {
  id: string;
  labellerVersion: string;
  source: DataSource;
  createdAt: string;
  closedAt: string | null;
  requestedSize: number;
  drawnSize: number;
  eligibleVideos: number;
  eligibleChannels: number;
  answered: number;
  gate: LabelCheckGate | null;
}

export interface FormatOption { key: string; name: string; description: string; }
export interface StoryTypeOption { type: StoryType; name: string; meaning: string; }

export interface LabelCheckItem {
  position: number;
  title: string | null;
  durationSeconds: number | null;
  likelyShort: boolean | null;
  madeForKids: boolean | null;
  categoryId: string | null;
  titleKeptUntil: string | null;
  answerable: boolean;
  dropReason: LabelCheckDropReason | null;
  ownerFormatKey: string | null;
  ownerStoryType: StoryType | null;
  answeredAt: string | null;
}

export interface LabelCheckItems {
  sampleId: string;
  labellerVersion: string;
  source: DataSource;
  isFixture: boolean;
  isClosed: boolean;
  size: number;
  answered: number;
  stillToAnswer: number;
  formats: FormatOption[];
  storyTypes: StoryTypeOption[];
  precedenceRule: string;
  items: LabelCheckItem[];
}

export interface Agreement { agreements: number; answered: number; rate: number; low: number; high: number; }

export interface Disagreement {
  position: number;
  title: string | null;
  llmFormatKey: string;
  llmStoryType: StoryType | null;
  llmFailed: boolean;
  ownerFormatKey: string;
  ownerStoryType: StoryType | null;
  formatAgrees: boolean;
  storyAgrees: boolean;
}

export interface LabelCheckResult {
  sampleId: string;
  isClosed: boolean;
  isFixture: boolean;
  size: number;
  answered: number;
  format: Agreement | null;
  story: Agreement | null;
  bothAgreements: number | null;
  excluded: number | null;
  droppedByReason: Record<string, number>;
  gate: LabelCheckGate | null;
  disagreements: Disagreement[];
  rangeNote: string;
}

export interface LabelCheckAnswer { formatKey: string; storyType: StoryType; }
