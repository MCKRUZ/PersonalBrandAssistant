import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { NEVER, of, throwError } from 'rxjs';
import { NO_CHANNELS, OWNER_FIXTURE_BANNER, ResultsOwnerComponent } from './owner-section.component';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannels } from './owner.model';
import { FORMATS, channel, owner, predictions } from './owner.testing';

// Slice 8, layout A: the form beside a table of the owner's channels. Each row must show the odds locked at the
// headline level, then how the channel ended; a wrong cell here would tell the owner the odds held when they didn't.
describe('ResultsOwnerComponent', () => {
  let fixture: ComponentFixture<ResultsOwnerComponent>;
  let service: jasmine.SpyObj<OwnerChannelsService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const q = (id: string) => el().querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
  const text = (node: Element | null) => node?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

  function render(data: OwnerChannels | 'error'): void {
    service = jasmine.createSpyObj<OwnerChannelsService>('OwnerChannelsService', ['get', 'register', 'addNote', 'shortGuessCheck']);
    service.get.and.returnValue(data === 'error' ? throwError(() => new HttpErrorResponse({ status: 500 })) : of(data));
    service.register.and.returnValue(NEVER);
    TestBed.configureTestingModule({
      imports: [ResultsOwnerComponent],
      providers: [{ provide: OwnerChannelsService, useValue: service }],
    });
    fixture = TestBed.createComponent(ResultsOwnerComponent);
    fixture.componentRef.setInput('formats', FORMATS);
    fixture.detectChanges();
  }

  it('should say nothing is registered yet, offer only active formats, and flag synthetic data', () => {
    render(owner());
    expect(text(q('owner-empty'))).toBe(NO_CHANNELS);
    expect(text(q('owner-fixture-banner'))).toBe(OWNER_FIXTURE_BANNER);
    const options = Array.from(el().querySelectorAll('[data-testid="owner-format"] option')).map(o => o.textContent?.trim());
    expect(options).toEqual(['Reddit story narration', 'Sleep story']);
    expect(q('owner-summary')).toBeNull();
    expect(q('owner-short-guess')).not.toBeNull();
    expect(service.shortGuessCheck).not.toHaveBeenCalled();
  });

  it('should show a running channel with its locked headline odds, its day and its videos', () => {
    render(owner({ synthetic: false, channels: [channel()] }));
    expect(q('owner-fixture-banner')).toBeNull();
    const row = text(q('owner-row-row-1'));
    expect(row).toContain('Reddit story narration');
    expect(row).toContain('18% 9% to 30%');
    expect(row).toContain('12% 10% to 15%');
    expect(row).toContain('Day 23 of 60, 4 videos');
    expect(row).toContain('Due 2027-05-19');
    expect(row).toContain('Read 2027-03-25');
    expect(text(el().querySelector('[data-testid="owner-table"] tr'))).toContain('B1 at 10,000');
  });

  // The window is the one locked at registration, never a number typed into the page.
  it('should count to the window the channel was registered with', () => {
    render(owner({ channels: [channel({ observationDays: 30 }), channel({ id: 'row-9', observationDays: 30, dayCount: 41 })] }));
    expect(text(q('owner-row-row-1'))).toContain('Day 23 of 30, 4 videos');
    expect(text(q('owner-row-row-9'))).toContain('Day 30 of 30, 4 videos');
  });

  it('should show how a finished channel ended at each level, never-posted counted as a miss, and that it stopped', () => {
    const done = channel({ id: 'row-2', predictions: predictions(['B1', 'B0'], ['Success', 'Failure', 'NeverStarted'], true) });
    render(owner({ channels: [done] }));
    const stands = text(q('owner-row-row-2')!.querySelector('[data-testid="owner-stands"]'));
    expect(stands).toContain('1,000: Reached it');
    expect(stands).toContain('10,000: Fell short');
    expect(stands).toContain('100,000: Never posted, scored as a miss');
    expect(stands).toContain('Stopped posting');
    expect(text(q('owner-row-row-2'))).toContain('Result 2027-05-19');
  });

  it('should say every figure here is our own', () => {
    render(owner());
    expect(text(q('owner-ours'))).toContain('our own estimate');
  });

  it('should say a deleted channel was deleted while it waits for its result', () => {
    render(owner({ channels: [channel({ status: 'Vanished' })] }));
    expect(text(q('owner-stands'))).toContain('Channel deleted');
  });

  it('should say an unscorable ending is not scored', () => {
    const missing = channel({ predictions: predictions(['B1', 'B0'], ['MissingReadings', 'PoorlyWatched', 'CrossedViewCountChange']) });
    render(owner({ channels: [missing] }));
    const stands = text(q('owner-stands'));
    expect(stands).toContain('Missing readings, not scored');
    expect(stands).toContain('Too few checks, not scored');
    expect(stands).toContain('Crossed a view-count change, not scored');
  });

  it('should show the summary only when the server gives one, beside B0 on the same channels', () => {
    render(owner({
      channels: [channel()],
      summary: { level: 10000, scoredChannels: 2, sentence: 'Averages over 2 scored channels. Calibration is not shown below 20.',
        models: [{ kind: 'B1', channels: 2, averageBrier: 0.391, b0AverageBrier: 0.388, averageWorstCaseBrier: 0.391 }] },
    }));
    expect(text(q('owner-summary'))).toContain('at 10,000 views');
    const cells = Array.from(q('owner-summary-B1')!.querySelectorAll('td')).map(c => text(c));
    expect(cells).toEqual(['This format (B1)', '2', '0.39', '0.39', '0.39']);
    expect(text(q('owner-summary-sentence'))).toContain('Calibration is not shown below 20.');
  });

  it('should add a newly registered channel to the table without reloading', () => {
    render(owner());
    fixture.componentInstance.onRegistered(channel());
    fixture.detectChanges();
    expect(q('owner-empty')).toBeNull();
    expect(q('owner-row-row-1')).not.toBeNull();
    expect(service.get).toHaveBeenCalledTimes(1);
  });

  it('should add a note to its own channel only', () => {
    render(owner({ channels: [channel(), channel({ id: 'row-2' })] }));
    fixture.componentInstance.onNoteAdded('row-2', { id: 'n1', writtenAt: '2027-03-26T10:00:00Z', text: 'New narrator.' });
    const channels = fixture.componentInstance.owner()!.channels;
    expect(channels[0].channelNotes).toEqual([]);
    expect(channels[1].channelNotes.map(n => n.text)).toEqual(['New narrator.']);
    fixture.detectChanges();
    expect(text(q('owner-detail-row-2')!.querySelector('[data-testid="owner-note-count"]'))).toBe('1 note');
  });

  it('should show each owner step\'s last run', () => {
    render(owner({ steps: [{ step: 'OwnerTracking', ending: 'Finished', endedAt: '2027-03-25T06:10:00Z' }] }));
    expect(text(q('owner-health'))).toContain('Owner tracking: Finished');
  });

  it('should say the section is missing when it fails to load, without anything else', () => {
    render('error');
    expect(text(q('owner-error'))).toBe('Your channels could not be loaded.');
    expect(q('owner-register')).toBeNull();
  });
});
