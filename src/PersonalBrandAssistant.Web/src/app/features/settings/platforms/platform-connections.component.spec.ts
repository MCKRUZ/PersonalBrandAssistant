import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { DOCUMENT } from '@angular/common';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute } from '@angular/router';
import { of, throwError } from 'rxjs';
import { PlatformConnectionsComponent } from './platform-connections.component';
import { PlatformConnectionService } from '../services/platform-connection.service';
import type { PlatformStatus } from '../models/platform-connection.model';

describe('PlatformConnectionsComponent', () => {
  let component: PlatformConnectionsComponent;
  let fixture: ComponentFixture<PlatformConnectionsComponent>;
  let mockService: jasmine.SpyObj<PlatformConnectionService>;

  const mockPlatforms: PlatformStatus[] = [
    {
      platform: 'Blog',
      isConnected: true,
      status: 'Connected',
      expiresAt: null,
      lastPublishDate: null,
      capabilities: null,
    },
    {
      platform: 'LinkedIn',
      isConnected: false,
      status: 'NotConfigured',
      expiresAt: null,
      lastPublishDate: null,
      capabilities: null,
    },
    {
      platform: 'Medium',
      isConnected: false,
      status: 'NotConfigured',
      expiresAt: null,
      lastPublishDate: null,
      capabilities: null,
    },
  ];

  beforeEach(async () => {
    mockService = jasmine.createSpyObj('PlatformConnectionService', [
      'getPlatforms',
      'getAuthorizeUrl',
      'storeCredentials',
      'disconnect',
      'getStatus',
    ]);
    mockService.getStatus.and.returnValue(of({ status: 'NotConfigured', hasStoredCredential: false }));
    mockService.getPlatforms.and.returnValue(of(mockPlatforms));
    mockService.getAuthorizeUrl.and.callFake(
      (p: string) => `/api/auth/${p}/authorize`
    );

    await TestBed.configureTestingModule({
      imports: [PlatformConnectionsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PlatformConnectionService, useValue: mockService },
        {
          provide: ActivatedRoute,
          useValue: { queryParams: of({}) },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PlatformConnectionsComponent);
    component = fixture.componentInstance;
  });

  it('should load platforms on init', fakeAsync(() => {
    fixture.detectChanges();
    tick();
    expect(mockService.getPlatforms).toHaveBeenCalled();
    expect(component.platforms).toEqual(mockPlatforms);
    expect(component.loading).toBeFalse();
  }));

  it('should render platform cards', fakeAsync(() => {
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    const cards = fixture.nativeElement.querySelectorAll('app-platform-card');
    expect(cards.length).toBe(5);
  }));

  it('should show error state when API fails', fakeAsync(() => {
    mockService.getPlatforms.and.returnValue(throwError(() => new Error('fail')));
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    expect(component.error).toBeTrue();
    expect(fixture.nativeElement.querySelector('.error-state')).toBeTruthy();
  }));

  it('should show success notification from query param', fakeAsync(() => {
    TestBed.resetTestingModule();
    mockService.getPlatforms.and.returnValue(of(mockPlatforms));

    TestBed.configureTestingModule({
      imports: [PlatformConnectionsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PlatformConnectionService, useValue: mockService },
        {
          provide: ActivatedRoute,
          useValue: { queryParams: of({ connected: 'LinkedIn' }) },
        },
      ],
    });

    const fix = TestBed.createComponent(PlatformConnectionsComponent);
    fix.detectChanges();
    tick();

    expect(fix.componentInstance.notification?.type).toBe('success');
    expect(fix.componentInstance.notification?.message).toContain('LinkedIn');
  }));

  it('should show error notification from query param', fakeAsync(() => {
    TestBed.resetTestingModule();
    mockService.getPlatforms.and.returnValue(of(mockPlatforms));

    TestBed.configureTestingModule({
      imports: [PlatformConnectionsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PlatformConnectionService, useValue: mockService },
        {
          provide: ActivatedRoute,
          useValue: { queryParams: of({ error: 'auth_failed' }) },
        },
      ],
    });

    const fix = TestBed.createComponent(PlatformConnectionsComponent);
    fix.detectChanges();
    tick();

    expect(fix.componentInstance.notification?.type).toBe('error');
  }));

  it('should call disconnect and reload on disconnect event', fakeAsync(() => {
    mockService.disconnect.and.returnValue(of(null));
    fixture.detectChanges();
    tick();

    const callsBefore = mockService.getPlatforms.calls.count();
    component.onDisconnect('LinkedIn');
    tick();

    expect(mockService.disconnect).toHaveBeenCalledWith('LinkedIn');
    expect(mockService.getPlatforms.calls.count()).toBeGreaterThan(callsBefore);
  }));

  describe('disconnecting YouTube', () => {
    let confirmSpy: jasmine.Spy;

    beforeEach(() => {
      confirmSpy = spyOn(TestBed.inject(DOCUMENT).defaultView!, 'confirm');
    });

    it('should explain what will be deleted and do nothing if the owner cancels', fakeAsync(() => {
      confirmSpy.and.returnValue(false);
      fixture.detectChanges();
      tick();

      component.onDisconnect('YouTube');
      tick();

      const message = confirmSpy.calls.mostRecent().args[0] as string;
      expect(message).toContain('revoke');
      expect(message).toContain('delete');
      expect(mockService.disconnect).not.toHaveBeenCalled();
    }));

    it('should disconnect once the owner confirms', fakeAsync(() => {
      confirmSpy.and.returnValue(true);
      mockService.disconnect.and.returnValue(of(null));
      fixture.detectChanges();
      tick();

      component.onDisconnect('YouTube');
      tick();

      expect(mockService.disconnect).toHaveBeenCalledWith('YouTube');
    }));

    it('should show the reason when Google could not confirm and nothing was deleted', fakeAsync(() => {
      confirmSpy.and.returnValue(true);
      mockService.disconnect.and.returnValue(throwError(() => new HttpErrorResponse({
        status: 502,
        error: { detail: 'Google could not confirm the YouTube revocation, so nothing was deleted.' },
      })));
      fixture.detectChanges();
      tick();

      component.onDisconnect('YouTube');
      tick();

      expect(component.notification?.type).toBe('error');
      expect(component.notification?.message).toContain('nothing was deleted');
    }));

    it('should tell the owner to remove access on Google when a token could not be revoked', fakeAsync(() => {
      confirmSpy.and.returnValue(true);
      mockService.disconnect.and.returnValue(of({ revokeAtGoogleNeeded: true }));
      fixture.detectChanges();
      tick();

      component.onDisconnect('YouTube');
      tick();

      expect(component.notification?.message).toContain('myaccount.google.com/permissions');
    }));

    it('should offer no YouTube disconnect when nothing is stored', fakeAsync(() => {
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const button = fixture.nativeElement.querySelector('[data-testid="youtube-disconnect"]');
      expect(button).toBeNull();
    }));

    it('should disconnect from the YouTube card even when the stored token no longer works', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({ status: 'NotConfigured', hasStoredCredential: true }));
      confirmSpy.and.returnValue(true);
      mockService.disconnect.and.returnValue(of({ revokeAtGoogleNeeded: false }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const button = fixture.nativeElement.querySelector('[data-testid="youtube-disconnect"]') as HTMLButtonElement;
      button.click();
      tick();

      expect(mockService.getStatus).toHaveBeenCalledWith('YouTube');
      expect(mockService.disconnect).toHaveBeenCalledWith('YouTube');
    }));

    it('should still offer the YouTube disconnect when the other platforms fail to load', fakeAsync(() => {
      mockService.getPlatforms.and.returnValue(throwError(() => new Error('down')));
      mockService.getStatus.and.returnValue(of({ status: 'Connected', hasStoredCredential: true }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('[data-testid="youtube-disconnect"]')).not.toBeNull();
    }));

    // Developer Policies III.D.2: PBA deletes the YouTube data once every token has stopped refreshing for
    // 25 days, so the owner must see the date while there is still time to reconnect.
    it('should warn with the deletion date when every YouTube token has stopped refreshing', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({
        status: 'Connected', hasStoredCredential: true, deletionDueAt: '2027-01-19T12:00:00+00:00',
      }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const card = fixture.nativeElement.querySelector('[data-testid="youtube-connection"]') as HTMLElement;
      const warning = card.querySelector('[data-testid="youtube-deletion-warning"]') as HTMLElement;
      expect(warning.textContent).toContain('January 19, 2027');
      // Analytics offers Reconnect only for a switched-off connection, so the warning carries its own link.
      const reconnect = warning.querySelector('[data-testid="youtube-reconnect"]') as HTMLAnchorElement;
      expect(reconnect.getAttribute('href')).toBe('/api/auth/youtube/authorize?purpose=analytics');
      expect(card.textContent).toContain('Needs reconnecting');
    }));

    it('should say the deletion comes at the next check once its date has passed', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({
        status: 'NotConfigured', hasStoredCredential: true, deletionDueAt: '2020-01-01T00:00:00+00:00',
      }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const warning = fixture.nativeElement.querySelector('[data-testid="youtube-deletion-warning"]') as HTMLElement;
      expect(warning.textContent).toContain('at its next check');
      expect(warning.textContent).not.toContain('2020');
    }));

    // Uploads have their own YouTube consent, so a dead upload connection needs its own way back.
    it('should offer to reconnect uploads when the upload connection no longer works', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({ status: 'Connected', hasStoredCredential: true, uploads: 'NeedsReconnect' }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const link = fixture.nativeElement.querySelector('[data-testid="youtube-uploads-connect"]') as HTMLAnchorElement;
      expect(link.textContent).toContain('Reconnect uploads');
      expect(link.getAttribute('href')).toBe('/api/auth/youtube/authorize?purpose=publishing');
    }));

    it('should offer to connect uploads when none is stored', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({ status: 'Connected', hasStoredCredential: true, uploads: 'NotConnected' }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const link = fixture.nativeElement.querySelector('[data-testid="youtube-uploads-connect"]') as HTMLAnchorElement;
      expect(link.textContent).toContain('Connect uploads');
    }));

    it('should offer no upload link while uploads are connected', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({ status: 'Connected', hasStoredCredential: true, uploads: 'Connected' }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('[data-testid="youtube-uploads-connect"]')).toBeNull();
    }));

    it('should show no deletion warning while a YouTube token still refreshes', fakeAsync(() => {
      mockService.getStatus.and.returnValue(of({ status: 'Connected', hasStoredCredential: true, deletionDueAt: null }));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('[data-testid="youtube-deletion-warning"]')).toBeNull();
    }));

    it('should say the YouTube state is unknown, not disconnected, when its check fails', fakeAsync(() => {
      mockService.getStatus.and.returnValue(throwError(() => new Error('down')));
      fixture.detectChanges();
      tick();
      fixture.detectChanges();

      const card = fixture.nativeElement.querySelector('[data-testid="youtube-connection"]') as HTMLElement;
      expect(card.textContent).toContain("Couldn't check YouTube");
      expect(card.textContent).not.toContain('Not connected');
      expect(card.querySelector('[data-testid="youtube-retry"]')).not.toBeNull();
    }));

    it('should not ask before disconnecting other platforms', fakeAsync(() => {
      mockService.disconnect.and.returnValue(of(null));
      fixture.detectChanges();
      tick();

      component.onDisconnect('LinkedIn');
      tick();

      expect(confirmSpy).not.toHaveBeenCalled();
    }));
  });

  it('should call storeCredentials and reload on submit', fakeAsync(() => {
    mockService.storeCredentials.and.returnValue(of(void 0));
    fixture.detectChanges();
    tick();

    const callsBefore = mockService.getPlatforms.calls.count();
    component.onCredentialsSubmitted({
      platform: 'Medium',
      credentials: { token: 'test-token-12345' },
    });
    tick();

    expect(mockService.storeCredentials).toHaveBeenCalledWith('Medium', {
      token: 'test-token-12345',
    });
    expect(mockService.getPlatforms.calls.count()).toBeGreaterThan(callsBefore);
  }));
});
