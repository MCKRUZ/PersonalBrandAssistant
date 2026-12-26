import {
  chanceText, dateOf, daysBetween, firstSentence, gainRole, gainText, levelsShipFirst, shareText, tailRange,
} from './models-format';
import { verdict } from './models.testing';

describe('models-format', () => {
  it('should never round a share just under the bar up to the bar', () => {
    expect(shareText(0.796)).toBe('79.6%');
    expect(shareText(0.79999)).toBe('79.9%');
    expect(shareText(0.8)).toBe('80%');
  });

  it('should name the two-sided range a one-sided tail gives', () => {
    expect(tailRange(0.005)).toBe('99%');
    expect(tailRange(0.025)).toBe('95%');
    expect(tailRange(0.0025)).toBe('99.5%');
  });

  it('should sign gains and keep four decimals, with no sign on a gain that rounds to zero', () => {
    expect(gainText(0.0041)).toBe('+0.0041');
    expect(gainText(-0.0004)).toBe('-0.0004');
    expect(gainText(0)).toBe('0.0000');
    expect(gainText(-0.00000003)).toBe('0.0000');
  });

  it('should show a chance with one decimal under 25% and whole points above', () => {
    expect(chanceText(0.034)).toBe('3.4%');
    expect(chanceText(0.3)).toBe('30%');
  });

  it('should say which verdict each comparison decides, as the ship rule reads them', () => {
    const aFailed = { ...verdict().figures, modelAFailed: 'A did not beat B1' };
    expect(gainRole({ candidate: 'A', comparison: 'B1' }, aFailed)).toBe('decides Model A');
    expect(gainRole({ candidate: 'A', comparison: 'A0' }, aFailed)).toBe('decides Model A');
    expect(gainRole({ candidate: 'B', comparison: 'A' }, aFailed)).toBe('decides Model B');
    expect(gainRole({ candidate: 'B', comparison: 'B1' }, aFailed)).toBe('decides Model B');
    expect(gainRole({ candidate: 'A0', comparison: 'B1' }, aFailed)).toBe('reported only');
  });

  it('should not say B against B1 decides Model B when Model A shipped, because B is then judged against A only', () => {
    const aShips = verdict().figures;
    expect(aShips.modelAFailed).toBeNull();
    expect(gainRole({ candidate: 'B', comparison: 'B1' }, aShips)).toBe('reported only');
    expect(gainRole({ candidate: 'B', comparison: 'A' }, aShips)).toBe('decides Model B');
  });

  it('should say no comparison decided anything when too few channels were scored', () => {
    const f = verdict().figures;
    const few = { ...f, counts: { ...f.counts, scored: f.counts.minimumScored - 1 } };
    expect(gainRole({ candidate: 'A', comparison: 'B1' }, few)).toBe('not used: too few scored');
    expect(gainRole({ candidate: 'B', comparison: 'A' }, few)).toBe('not used: too few scored');
  });

  it('should keep the calendar date the server stored, whatever the browser time zone', () => {
    expect(dateOf('2027-06-01T23:30:00+00:00')).toBe('2027-06-01');
    expect(daysBetween('2027-11-02T03:00:00+00:00', '2028-01-26T03:00:00+00:00')).toBe(85);
  });

  it('should put the ship level first and the rest in order', () => {
    expect(levelsShipFirst(verdict().figures).map(l => l.level)).toEqual([10000, 1000, 100000]);
  });

  it('should cut a preview at the first sentence', () => {
    expect(firstSentence('Model B did not beat the models before it. The condition that failed: x.')).toBe(
      'Model B did not beat the models before it.');
    expect(firstSentence('One sentence only.')).toBe('One sentence only.');
  });
});
