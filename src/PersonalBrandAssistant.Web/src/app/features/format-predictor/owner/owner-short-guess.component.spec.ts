import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { OwnerShortGuessComponent, SHORT_GUESS_FAILED } from './owner-short-guess.component';
import { OwnerChannelsService } from './owner.service';
import { shortGuess } from './owner.testing';

// Each run spends the owner's Google quota, so it runs only on request; its table must show how often each guess was
// wrong with its range, and a failure must show only the server's fixed sentence.
describe('OwnerShortGuessComponent', () => {
  let fixture: ComponentFixture<OwnerShortGuessComponent>;
  let service: jasmine.SpyObj<OwnerChannelsService>;
  const q = (id: string) => (fixture.nativeElement as HTMLElement).querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
  const text = (id: string) => q(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

  beforeEach(() => {
    service = jasmine.createSpyObj<OwnerChannelsService>('OwnerChannelsService', ['shortGuessCheck']);
    TestBed.configureTestingModule({ imports: [OwnerShortGuessComponent], providers: [{ provide: OwnerChannelsService, useValue: service }] });
    fixture = TestBed.createComponent(OwnerShortGuessComponent);
    fixture.detectChanges();
  });

  function run(): void {
    q('short-guess-run')!.click();
    fixture.detectChanges();
  }

  it('should ask YouTube only when the owner presses the button', () => {
    expect(service.shortGuessCheck).not.toHaveBeenCalled();
    service.shortGuessCheck.and.returnValue(of(shortGuess()));
    run();
    expect(service.shortGuessCheck).toHaveBeenCalledTimes(1);
    expect(text('short-guess-run')).toBe('Run the check again');
  });

  it('should show how often each guess was wrong, with its range, and what was left out', () => {
    service.shortGuessCheck.and.returnValue(of(shortGuess()));
    run();
    expect(text('short-guess-wrong-short')).toBe('6 of 137, 4% (2% to 9%)');
    expect(text('short-guess-wrong-long')).toBe('4 of 56, 7% (3% to 16%)');
    expect(text('short-guess-left-out')).toContain('3 live streams');
    expect(text('short-guess-left-out')).toContain('412 uploads listed, 200 in the report');
  });

  it('should say "no videos" for a guess no video got', () => {
    service.shortGuessCheck.and.returnValue(of({ ...shortGuess(), guessedLong: { videos: 0, wrong: 0, share: null, low: null, high: null } }));
    run();
    expect(text('short-guess-wrong-long')).toBe('no videos');
  });

  it('should show the server\'s fixed sentence on failure, and a generic one otherwise', () => {
    service.shortGuessCheck.and.returnValue(throwError(() => new HttpErrorResponse({
      status: 500, error: { detail: 'YouTube didn\'t answer the Short-guess check. Try again later.' } })));
    run();
    expect(text('short-guess-error')).toBe('YouTube didn\'t answer the Short-guess check. Try again later.');

    service.shortGuessCheck.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500, error: null })));
    run();
    expect(text('short-guess-error')).toBe(SHORT_GUESS_FAILED);
  });
});
