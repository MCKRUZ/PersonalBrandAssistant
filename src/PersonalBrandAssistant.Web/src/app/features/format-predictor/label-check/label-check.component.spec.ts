import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { FIXTURE_BANNER, LabelCheckComponent } from './label-check.component';
import { LabelCheckService } from './label-check.service';
import { LabelCheckItem, LabelCheckItems, LabelCheckResult, LabelCheckSample } from './label-check.model';

function item(position: number, extra: Partial<LabelCheckItem> = {}): LabelCheckItem {
  return {
    position, title: `Title ${position}`, durationSeconds: 125, likelyShort: false, madeForKids: false, categoryId: '27',
    titleKeptUntil: '2027-01-20T00:00:00Z', answerable: true, dropReason: null, ownerFormatKey: null, ownerStoryType: null,
    answeredAt: null, ...extra,
  };
}

function items(list: LabelCheckItem[], extra: Partial<LabelCheckItems> = {}): LabelCheckItems {
  const answered = list.filter(i => i.answeredAt).length;
  return {
    sampleId: 's1', labellerVersion: 'v1', source: 'Fixture', isFixture: true, isClosed: false, size: list.length, answered,
    stillToAnswer: list.filter(i => i.answerable && !i.answeredAt).length,
    formats: [{ key: 'alpha', name: 'Alpha', description: 'Alpha videos' }],
    storyTypes: [{ type: 'Explainer', name: 'Explainer', meaning: 'Explains a thing' }],
    precedenceRule: 'Pick the first that fits.', items: list, ...extra,
  };
}

const sample: LabelCheckSample = {
  id: 's1', labellerVersion: 'v1', source: 'Fixture', createdAt: '2026-12-23T10:00:00Z', closedAt: null, requestedSize: 100,
  drawnSize: 2, eligibleVideos: 2, eligibleChannels: 2, answered: 0, gate: null,
};

describe('LabelCheckComponent', () => {
  let fixture: ComponentFixture<LabelCheckComponent>;
  let service: jasmine.SpyObj<LabelCheckService>;
  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const q = (id: string) => (fixture.nativeElement as HTMLElement).querySelector(`[data-testid="${id}"]`) as HTMLElement | null;

  beforeEach(() => {
    service = jasmine.createSpyObj<LabelCheckService>('LabelCheckService', ['list', 'start', 'items', 'answer', 'close', 'result']);
    service.list.and.returnValue(of([sample]));
    TestBed.configureTestingModule({ imports: [LabelCheckComponent], providers: [{ provide: LabelCheckService, useValue: service }] });
    fixture = TestBed.createComponent(LabelCheckComponent);
    fixture.detectChanges();
  });

  it('offers to resume when a check is open', () => {
    expect(q('start')?.textContent).toContain('Resume check');
  });

  it('shows the first unanswered item, the fixture banner and progress, and nothing of the LLM', () => {
    service.start.and.returnValue(of(sample));
    service.items.and.returnValue(of(items([item(1, { answeredAt: 'x', ownerFormatKey: 'alpha', ownerStoryType: 'Explainer' }), item(2)])));

    q('start')!.click();
    fixture.detectChanges();

    expect(q('fixture-banner')?.textContent).toContain(FIXTURE_BANNER);
    expect(q('item-title')?.textContent).toContain('Title 2');
    expect(q('progress')?.textContent).toContain('1 of 2 answered, 1 still to answer');
    expect(text().toLowerCase()).not.toContain('llm');
  });

  it('keeps Close disabled until every answerable item is answered', () => {
    service.start.and.returnValue(of(sample));
    service.items.and.returnValue(of(items([item(1), item(2)])));
    q('start')!.click();
    fixture.detectChanges();
    expect((q('close') as HTMLButtonElement).disabled).toBeTrue();

    service.items.and.returnValue(of(items([item(1, { answeredAt: 'x' }), item(2, { answerable: false, dropReason: 'TitleGone' })])));
    fixture.componentInstance.open('s1');
    fixture.detectChanges();

    expect((q('close') as HTMLButtonElement).disabled).toBeFalse();
  });

  it('saves an answer and moves to the next unanswered item', () => {
    service.start.and.returnValue(of(sample));
    service.items.and.returnValue(of(items([item(1), item(2)])));
    service.answer.and.returnValue(of(undefined));
    q('start')!.click();
    fixture.detectChanges();

    service.items.and.returnValue(of(items([item(1, { answeredAt: 'x' }), item(2)])));
    fixture.componentInstance.save({ formatKey: 'alpha', storyType: 'Explainer' });
    fixture.detectChanges();

    expect(service.answer).toHaveBeenCalledWith('s1', 1, { formatKey: 'alpha', storyType: 'Explainer' });
    expect(q('item-title')?.textContent).toContain('Title 2');
  });

  it('shows the server\'s reason when an answer is refused', () => {
    service.start.and.returnValue(of(sample));
    service.items.and.returnValue(of(items([item(1)])));
    service.answer.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: 'This item can\'t be answered: TitleGone.' })));
    q('start')!.click();
    fixture.detectChanges();

    fixture.componentInstance.save({ formatKey: 'alpha', storyType: 'Explainer' });
    fixture.detectChanges();

    expect(q('error')?.textContent).toContain('TitleGone');
  });

  it('shows the frozen result for a closed check', () => {
    const result: LabelCheckResult = {
      sampleId: 's1', isClosed: true, isFixture: true, size: 1, answered: 1,
      format: { agreements: 1, answered: 1, rate: 1, low: 0.27, high: 1 }, story: { agreements: 0, answered: 1, rate: 0, low: 0, high: 0.73 },
      bothAgreements: 0, excluded: 0, droppedByReason: {}, gate: 'NotOnRealData',
      disagreements: [{ position: 1, title: 'Title 1', llmFormatKey: 'alpha', llmStoryType: 'HowTo', llmFailed: false,
        ownerFormatKey: 'alpha', ownerStoryType: 'Explainer', formatAgrees: true, storyAgrees: false }],
      rangeNote: 'Each range is a 90% interval.',
    };
    service.items.and.returnValue(of(items([item(1, { answeredAt: 'x' })], { isClosed: true })));
    service.result.and.returnValue(of(result));

    fixture.componentInstance.open('s1');
    fixture.detectChanges();

    expect(q('gate')?.textContent).toContain('synthetic data');
    expect(q('label-check-item')).toBeNull();
    expect(text()).toContain('Alpha, How-to');
    expect(text()).toContain('Alpha, Explainer');
    expect(q('close')).toBeNull();
  });
});
