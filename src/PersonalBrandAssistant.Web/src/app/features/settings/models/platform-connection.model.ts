export type ConnectionStatus = 'Connected' | 'Expired' | 'NotConfigured';

export interface PlatformStatus {
  platform: string;
  isConnected: boolean;
  status: ConnectionStatus;
  expiresAt: string | null;
  lastPublishDate: string | null;
  capabilities: PlatformCapabilities | null;
}

export interface PlatformCapabilities {
  maxCharacters: number;
  supportsMarkdown: boolean;
  supportsHtml: boolean;
  supportsImages: boolean;
  supportsScheduling: boolean;
  supportsThreads: boolean;
  supportedMediaTypes: string[];
}

// Body of DELETE /api/auth/YouTube. Other platforms answer with an empty body.
export interface DisconnectResult {
  revokeAtGoogleNeeded?: boolean;
}

export interface StoreCredentialsRequest {
  token?: string;
  email?: string;
  password?: string;
}

export interface ConnectionStatusResponse {
  status: ConnectionStatus;
  expiresAt?: string | null;
  // True when any token row is stored, even an expired or switched-off one, so it can still be disconnected.
  hasStoredCredential?: boolean;
  // YouTube only: set while every stored token has stopped refreshing; PBA deletes the YouTube data then.
  deletionDueAt?: string | null;
  // YouTube only: the upload connection, which has its own consent separate from statistics.
  uploads?: 'Connected' | 'NeedsReconnect' | 'NotConnected' | null;
}

export interface PlatformConfig {
  platform: string;
  displayName: string;
  description: string;
  connectionType: 'oauth' | 'token' | 'login' | 'none';
}
