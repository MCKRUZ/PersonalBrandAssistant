import { HttpErrorResponse } from '@angular/common/http';
import { endingAt, levelsOf, refusalsOf, standsOf, stoppedPosting } from './owner-format';
import { channel, predictions } from './owner.testing';

describe('owner-format', () => {
  describe('refusalsOf', () => {
    const fallback = 'Could not do it.';

    it('should pass on the server\'s own reasons for a 400 and a 409', () => {
      expect(refusalsOf(new HttpErrorResponse({ status: 400, error: ['a', 'b'] }), fallback)).toEqual(['a', 'b']);
      expect(refusalsOf(new HttpErrorResponse({ status: 409, error: 'taken' }), fallback)).toEqual(['taken']);
      expect(refusalsOf(new HttpErrorResponse({ status: 404, error: 'gone' }), fallback)).toEqual(['gone']);
    });

    // A 500's body can hold internals; nothing of it may reach the page.
    it('should never show the body of an unexpected error', () => {
      expect(refusalsOf(new HttpErrorResponse({ status: 500, error: 'NullReferenceException' }), fallback)).toEqual([fallback]);
      expect(refusalsOf(new HttpErrorResponse({ status: 400, error: { title: 'x' } }), fallback)).toEqual([fallback]);
      expect(refusalsOf(new HttpErrorResponse({ status: 0 }), fallback)).toEqual(['The server could not be reached.']);
    });
  });

  it('should list a channel\'s levels lowest first and find the ending at each', () => {
    const c = channel({ predictions: [...predictions(['B0'], ['Failure', 'Failure', 'Failure']), ...predictions(['B1'])].reverse() });
    expect(levelsOf(c)).toEqual([1000, 10000, 100000]);
    expect(endingAt(c, 10000)?.ending).toBe('Failure');
    expect(stoppedPosting(c)).toBeFalse();
    expect(stoppedPosting(channel({ predictions: predictions(['B1'], ['Failure', 'Failure', 'Failure'], true) }))).toBeTrue();
  });

  describe('standsOf', () => {
    it('should give one label per level when the endings differ, plus stopped posting', () => {
      const c = channel({ predictions: predictions(['B1'], ['Success', 'Success', 'Failure'], true) });
      expect(standsOf(c).map(p => p.text)).toEqual(['1,000: Reached it', '10,000: Reached it', '100,000: Fell short', 'Stopped posting']);
    });

    it('should say an ending once when every level shares it', () => {
      const c = channel({ predictions: predictions(['B1', 'B0'], ['Failure', 'Failure', 'Failure']) });
      expect(standsOf(c)).toEqual([{ text: 'Every level: Fell short', tone: 'bad' }]);
    });

    // A channel that never posted did not stop posting; saying so would read as a second, different fact.
    it('should not call a channel that never posted stopped', () => {
      const c = channel({ predictions: predictions(['B1'], ['NeverStarted', 'NeverStarted', 'NeverStarted'], true) });
      expect(standsOf(c).map(p => p.text)).toEqual(['Every level: Never posted, scored as a miss']);
    });

    it('should give nothing before any level is scored', () => {
      expect(standsOf(channel({ predictions: predictions(['B1']) }))).toEqual([]);
    });
  });
});
