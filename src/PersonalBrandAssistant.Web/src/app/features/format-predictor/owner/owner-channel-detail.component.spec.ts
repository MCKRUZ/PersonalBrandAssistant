import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { NO_MODEL_A, NOTE_FAILED, OwnerChannelDetailComponent } from './owner-channel-detail.component';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannel, OwnerNote } from './owner.model';
import { channel, predictions } from './owner.testing';

// Every locked figure for one channel, with its score once settled. A Brier score must sit under the figure it scores,
// and an ending that can't be scored shows its worst case instead.
describe('OwnerChannelDetailComponent', () => {
  let fixture: ComponentFixture<OwnerChannelDetailComponent>;
  let service: jasmine.SpyObj<OwnerChannelsService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const q = (id: string) => el().querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
  const cells = (id: string) => Array.from(q(id)?.querySelectorAll('td') ?? []).map(c => c.textContent?.replace(/\s+/g, ' ').trim());

  function render(c: OwnerChannel): void {
    service = jasmine.createSpyObj<OwnerChannelsService>('OwnerChannelsService', ['addNote']);
    TestBed.configureTestingModule({ imports: [OwnerChannelDetailComponent], providers: [{ provide: OwnerChannelsService, useValue: service }] });
    fixture = TestBed.createComponent(OwnerChannelDetailComponent);
    fixture.componentRef.setInput('channel', c);
    fixture.detectChanges();
  }

  it('should show B1 and B0 at every level, and say no Model A figure was locked', () => {
    render(channel());
    expect(cells('owner-locked-B1')).toEqual(['This format (B1)', '41% 28% to 55% 19 of 46 reached it',
      '18% 9% to 30% 19 of 46 reached it', '3% 0.4% to 9% 19 of 46 reached it']);
    expect(cells('owner-locked-B0')[0]).toBe('All formats (B0)');
    expect(q('owner-locked-A')).toBeNull();
    expect(q('owner-no-model-a')?.textContent?.trim()).toBe(NO_MODEL_A);
  });

  // Each level is judged on its own finished channels, so each figure shows the count it rests on.
  it('should show the channels behind each level\'s figure, not one level\'s count for all', () => {
    const counts = [46, 38, 30];
    render(channel({ predictions: predictions(['A', 'B1']).map(p => ({ ...p, channels: counts[[1000, 10000, 100000].indexOf(p.level)] })) }));
    expect(cells('owner-locked-B1').slice(1).map(c => c?.replace(/^.* (\d+ of \d+).*$/, '$1'))).toEqual(['19 of 46', '19 of 38', '19 of 30']);
    expect(cells('owner-locked-A')[3]).toContain('from 30 channels');
  });

  it('should put each Brier score under its own figure, and a worst case where the ending cannot be scored', () => {
    render(channel({ predictions: predictions(['A', 'B1', 'B0'], ['Success', 'Failure', 'MissingReadings']) }));
    const a = cells('owner-locked-A');
    expect(a[1]).toContain('Brier 0.30');     // (0.45 - 1)^2
    expect(a[2]).toContain('Brier 0.04');     // 0.21^2
    expect(a[3]).toContain('worst case 0.00'); // 0.04^2, counted as a failure
    expect(q('owner-no-model-a')).toBeNull();
  });

  it('should save a note and hand it up, and show the reason when it is refused', () => {
    render(channel());
    let added: OwnerNote | null = null;
    fixture.componentInstance.noteAdded.subscribe(n => (added = n));
    service.addNote.and.returnValue(of({ id: 'n1', writtenAt: '2027-03-26T10:00:00Z', text: 'New narrator.' }));
    fixture.componentInstance.draft = '  New narrator.  ';
    fixture.componentInstance.addNote();
    expect(service.addNote).toHaveBeenCalledOnceWith('row-1', 'New narrator.');
    expect(added).not.toBeNull();
    expect(fixture.componentInstance.draft).toBe('');

    service.addNote.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    fixture.componentInstance.draft = 'Another.';
    fixture.componentInstance.addNote();
    fixture.detectChanges();
    expect(q('owner-note-error')?.textContent?.trim()).toBe(NOTE_FAILED);
  });
});
