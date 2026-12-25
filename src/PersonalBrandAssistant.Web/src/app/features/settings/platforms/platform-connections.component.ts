import { Component, DestroyRef, OnInit, inject } from '@angular/core';
import { DatePipe, DOCUMENT } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { PlatformConnectionService } from '../services/platform-connection.service';
import { PlatformCardComponent } from './platform-card/platform-card.component';
import type {
  ConnectionStatusResponse,
  PlatformConfig,
  PlatformStatus,
  StoreCredentialsRequest,
} from '../models/platform-connection.model';

// YouTube's API policy requires revoking access and deleting stored data on disconnect,
// so the owner is told exactly what goes before anything is removed.
const YOUTUBE_DISCONNECT_WARNING =
  'Disconnect YouTube?\n\n' +
  'PBA will revoke its access with Google, then delete the YouTube statistics it stored ' +
  "and each video's YouTube ID, link and view, like and comment counts. " +
  'Your record of what was published, and when, stays. ' +
  'An upload waiting to retry will go out by itself only if you reconnect within about 3 hours; after that, retry it by hand.\n\n' +
  'This cannot be undone. You can reconnect later, but the deleted statistics will not come back.';

const GOOGLE_REVOKE_NEEDED =
  'PBA deleted its YouTube data, but a stored token could not be read, so PBA could not revoke it with Google. ' +
  "To finish, remove PBA's access at myaccount.google.com/permissions.";

@Component({
  selector: 'app-platform-connections',
  standalone: true,
  imports: [PlatformCardComponent, DatePipe],
  template: `
    @if (notification) {
      <div class="notification" [class]="notification.type">
        {{ notification.message }}
        <button class="dismiss" (click)="notification = null">&times;</button>
      </div>
    }

    @if (loading) {
      <div class="loading">Loading platforms...</div>
    } @else if (error) {
      <div class="error-state">
        <p>Failed to load platforms.</p>
        <button class="btn-retry" (click)="loadPlatforms()">Retry</button>
      </div>
    } @else {
      <div class="grid">
        @for (config of platformConfigs; track config.platform) {
          <app-platform-card
            [config]="config"
            [status]="getStatus(config.platform)"
            [loading]="loadingPlatform === config.platform"
            [credentialError]="credentialErrors[config.platform] ?? null"
            (connect)="onConnect($event)"
            (disconnect)="onDisconnect($event)"
            (credentialsSubmitted)="onCredentialsSubmitted($event)"
          />
        }
      </div>
    }

    <!-- Outside the platform list on purpose: disconnecting YouTube must not depend on that list loading. -->
    <div class="grid youtube-grid">
      <div class="card youtube-card" data-testid="youtube-connection">
        <div class="card-header">
          <div class="platform-info">
            <span class="platform-name">YouTube</span>
            <span class="platform-desc">Video uploads and channel statistics. Statistics connect from Analytics.</span>
          </div>
          <span class="youtube-state">{{ youTubeStateText() }}</span>
        </div>
        @if (youTube?.deletionDueAt; as dueAt) {
          <div class="youtube-warning" data-testid="youtube-deletion-warning" role="alert">
            <p>
              Google no longer accepts PBA's access to YouTube.
              @if (isPast(dueAt)) {
                PBA will delete its copy of your YouTube data at its next check, within 12 hours,
                unless you reconnect YouTube first.
              } @else {
                PBA will delete its copy of your YouTube data on {{ dueAt | date: 'longDate' }}
                unless you reconnect YouTube before then.
              }
            </p>
            <a class="btn-reconnect" data-testid="youtube-reconnect" href="/api/auth/youtube/authorize?purpose=analytics">
              Reconnect YouTube
            </a>
          </div>
        }
        @if (youTube?.uploads === 'NeedsReconnect' || youTube?.uploads === 'NotConnected') {
          <div class="youtube-uploads">
            <span>{{ youTube!.uploads === 'NeedsReconnect' ? 'Uploads need reconnecting.' : 'Uploads are not connected.' }}</span>
            <a class="btn-reconnect" data-testid="youtube-uploads-connect" href="/api/auth/youtube/authorize?purpose=publishing">
              {{ youTube!.uploads === 'NeedsReconnect' ? 'Reconnect uploads' : 'Connect uploads' }}
            </a>
          </div>
        }
        @if (youTubeCheckFailed) {
          <div class="card-actions">
            <button class="btn-retry" data-testid="youtube-retry" (click)="loadYouTube()">Retry</button>
          </div>
        } @else if (youTube?.hasStoredCredential) {
          <div class="card-actions">
            <button class="btn-disconnect" data-testid="youtube-disconnect"
                    (click)="onDisconnect('YouTube')" [disabled]="loadingPlatform === 'YouTube'">
              Disconnect and delete YouTube data
            </button>
          </div>
        }
      </div>
    </div>
  `,
  styles: [`
    .grid {
      display: grid; grid-template-columns: repeat(2, 1fr); gap: 16px;
    }
    @media (max-width: 768px) {
      .grid { grid-template-columns: 1fr; }
    }
    .loading { color: #8a8a96; padding: 40px 0; text-align: center; }
    .error-state { color: #8a8a96; padding: 40px 0; text-align: center; }
    .btn-retry {
      background: #c87156; color: #f0f0f5; border: none; border-radius: 6px;
      padding: 8px 16px; font-size: 14px; cursor: pointer; margin-top: 12px;
      font-family: inherit;
    }
    .notification {
      display: flex; align-items: center; justify-content: space-between;
      padding: 12px 16px; border-radius: 8px; margin-bottom: 16px; font-size: 14px;
    }
    .notification.success { background: rgba(74, 222, 128, 0.1); color: #4ade80; }
    .notification.error { background: rgba(248, 113, 113, 0.1); color: #f87171; }
    .dismiss {
      background: none; border: none; color: inherit; cursor: pointer;
      font-size: 18px; line-height: 1;
    }
    .card {
      background: #141418; border: 1px solid #2c2c36; border-radius: 8px;
      padding: 20px; display: flex; flex-direction: column; gap: 12px;
    }
    .card-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    .platform-info { display: flex; flex-direction: column; gap: 2px; }
    .platform-name { font-size: 16px; font-weight: 600; color: #f0f0f5; }
    .platform-desc { font-size: 13px; color: #8a8a96; }
    .youtube-grid { margin-top: 16px; }
    .youtube-state { font-size: 13px; color: #8a8a96; white-space: nowrap; }
    .youtube-warning {
      margin: 0 0 12px; padding: 8px 12px; font-size: 13px; line-height: 1.4; color: #fbbf24;
      background: rgba(251, 191, 36, 0.08); border: 1px solid rgba(251, 191, 36, 0.4); border-radius: 6px;
    }
    .youtube-warning p { margin: 0 0 8px; }
    .youtube-uploads {
      display: flex; align-items: center; justify-content: space-between; gap: 12px;
      margin: 0 0 12px; font-size: 13px; color: #8a8a96;
    }
    .btn-reconnect {
      display: inline-block; color: #fbbf24; border: 1px solid #fbbf24; border-radius: 6px;
      padding: 4px 12px; font-size: 13px; text-decoration: none;
    }
    .btn-reconnect:hover { background: rgba(251, 191, 36, 0.12); }
    .card-actions { display: flex; gap: 8px; }
    .btn-disconnect {
      background: transparent; color: #f87171; border: 1px solid #f87171; border-radius: 6px;
      padding: 8px 16px; font-size: 14px; cursor: pointer; font-family: inherit;
    }
    .btn-disconnect:hover:not(:disabled) { background: rgba(248, 113, 113, 0.1); }
    .btn-disconnect:disabled { opacity: 0.5; cursor: not-allowed; }
  `],
})
export class PlatformConnectionsComponent implements OnInit {
  private readonly service = inject(PlatformConnectionService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);

  readonly platformConfigs: PlatformConfig[] = [
    { platform: 'Blog', displayName: 'Blog', description: 'matthewkruczek.ai static site', connectionType: 'none' },
    { platform: 'Medium', displayName: 'Medium', description: 'Integration token authentication', connectionType: 'token' },
    { platform: 'Substack', displayName: 'Substack', description: 'Email/password authentication', connectionType: 'login' },
    { platform: 'LinkedIn', displayName: 'LinkedIn', description: 'OAuth 2.0 authentication', connectionType: 'oauth' },
    { platform: 'Twitter', displayName: 'Twitter / X', description: 'OAuth 2.0 with PKCE', connectionType: 'oauth' },
  ];

  platforms: PlatformStatus[] = [];
  youTube: ConnectionStatusResponse | null = null;
  youTubeCheckFailed = false;
  loading = true;
  error = false;
  loadingPlatform: string | null = null;
  credentialErrors: Record<string, string> = {};
  notification: { type: 'success' | 'error'; message: string } | null = null;

  ngOnInit(): void {
    this.loadPlatforms();
    this.route.queryParams
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((params) => {
        if (params['connected']) {
          const knownPlatform = this.platformConfigs.find(c => c.platform === params['connected']);
          if (knownPlatform) {
            this.notification = {
              type: 'success',
              message: `${knownPlatform.displayName} connected successfully`,
            };
            this.loadPlatforms();
          }
        }
        if (params['error']) {
          this.notification = {
            type: 'error',
            message: 'Authentication failed. Please try again.',
          };
        }
      });
  }

  loadPlatforms(): void {
    this.loadYouTube();
    this.loading = true;
    this.error = false;
    this.service.getPlatforms().subscribe({
      next: (platforms) => {
        this.platforms = platforms;
        this.loading = false;
      },
      error: () => {
        this.error = true;
        this.loading = false;
      },
    });
  }

  // YouTube is kept out of /api/platforms, which also feeds the publish-target picker; its card reads its own status.
  loadYouTube(): void {
    this.youTubeCheckFailed = false;
    this.service.getStatus('YouTube').subscribe({
      next: (status) => (this.youTube = status),
      error: () => {
        this.youTube = null;
        this.youTubeCheckFailed = true;
      },
    });
  }

  isPast(isoDate: string): boolean {
    return new Date(isoDate).getTime() <= Date.now();
  }

  youTubeStateText(): string {
    if (this.youTubeCheckFailed) return "Couldn't check YouTube";
    if (!this.youTube) return 'Checking...';
    if (!this.youTube.hasStoredCredential) return 'Not connected';
    if (this.youTube.deletionDueAt || this.youTube.status === 'NotConfigured') return 'Needs reconnecting';
    return 'Connected';
  }

  getStatus(platform: string): PlatformStatus | null {
    return this.platforms.find((p) => p.platform === platform) ?? null;
  }

  onConnect(platform: string): void {
    this.document.location!.href = this.service.getAuthorizeUrl(platform);
  }

  onDisconnect(platform: string): void {
    const isYouTube = platform.toLowerCase() === 'youtube';
    if (isYouTube && !this.document.defaultView?.confirm(YOUTUBE_DISCONNECT_WARNING)) {
      return;
    }

    this.loadingPlatform = platform;
    this.service.disconnect(platform).subscribe({
      next: (result) => {
        this.loadingPlatform = null;
        if (result?.revokeAtGoogleNeeded) {
          this.notification = { type: 'error', message: GOOGLE_REVOKE_NEEDED };
        }
        this.loadPlatforms();
      },
      error: (err: unknown) => {
        this.loadingPlatform = null;
        const detail = err instanceof HttpErrorResponse ? err.error?.detail : undefined;
        this.notification = {
          type: 'error',
          message: typeof detail === 'string' && detail ? detail : `Failed to disconnect ${platform}`,
        };
      },
    });
  }

  onCredentialsSubmitted(event: {
    platform: string;
    credentials: StoreCredentialsRequest;
  }): void {
    this.loadingPlatform = event.platform;
    const { [event.platform]: _, ...rest } = this.credentialErrors;
    this.credentialErrors = rest;
    this.service.storeCredentials(event.platform, event.credentials).subscribe({
      next: () => {
        this.loadingPlatform = null;
        this.notification = {
          type: 'success',
          message: `${event.platform} credentials saved`,
        };
        this.loadPlatforms();
      },
      error: (err) => {
        this.loadingPlatform = null;
        this.credentialErrors = {
          ...this.credentialErrors,
          [event.platform]: err.error?.message ?? 'Failed to save credentials',
        };
      },
    });
  }
}
