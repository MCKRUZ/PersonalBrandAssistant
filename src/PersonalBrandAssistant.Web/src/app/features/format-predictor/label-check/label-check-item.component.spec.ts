import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LabelCheckItemComponent } from './label-check-item.component';
import { LabelCheckAnswer, LabelCheckItem } from './label-check.model';

const base: LabelCheckItem = {
  position: 4, title: '<b>Bold</b> title', durationSeconds: 65, likelyShort: true, madeForKids: null, categoryId: '24',
  titleKeptUntil: '2027-01-20T00:00:00Z', answerable: true, dropReason: null, ownerFormatKey: null, ownerStoryType: null, answeredAt: null,
};

describe('LabelCheckItemComponent', () => {
  let fixture: ComponentFixture<LabelCheckItemComponent>;
  const el = () => fixture.nativeElement as HTMLElement;

  function render(item: LabelCheckItem): void {
    fixture.componentRef.setInput('item', item);
    fixture.detectChanges();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [LabelCheckItemComponent] });
    fixture = TestBed.createComponent(LabelCheckItemComponent);
    fixture.componentRef.setInput('formats', [{ key: 'zeta', name: 'Zebra facts', description: 'Zebras' },
      { key: 'alpha', name: 'Alpha', description: 'Alpha videos' }]);
    fixture.componentRef.setInput('storyTypes', [{ type: 'HowTo', name: 'How-to', meaning: 'Shows how' }]);
    fixture.componentRef.setInput('precedenceRule', 'Pick the first in this order: FictionalStory, HowTo.');
  });

  it('shows the title as text, never as markup', () => {
    render(base);
    const title = el().querySelector('[data-testid="item-title"]')!;
    expect(title.textContent).toContain('<b>Bold</b> title');
    expect(title.querySelector('b')).toBeNull();
    expect(el().textContent).toContain('1:05');
  });

  it('offers None of these and keeps Save disabled until both answers are chosen', () => {
    render(base);
    const save = el().querySelector('[data-testid="save-next"]') as HTMLButtonElement;
    expect(el().querySelector('[data-testid="format-select"]')!.textContent).toContain('None of these');
    expect(save.disabled).toBeTrue();

    fixture.componentInstance.form.setValue({ formatKey: 'none', storyType: 'HowTo' });
    fixture.detectChanges();

    expect(save.disabled).toBeFalse();
  });

  it('emits the chosen answer and shows the chosen meanings', () => {
    render(base);
    const emitted: LabelCheckAnswer[] = [];
    fixture.componentInstance.save.subscribe(a => emitted.push(a));

    fixture.componentInstance.form.setValue({ formatKey: 'alpha', storyType: 'HowTo' });
    fixture.detectChanges();
    fixture.componentInstance.submit();

    expect(emitted).toEqual([{ formatKey: 'alpha', storyType: 'HowTo' }]);
    expect(el().textContent).toContain('Alpha videos');
    expect(el().textContent).toContain('Shows how');
  });

  it('fills the form with a saved answer when the item changes', () => {
    render({ ...base, ownerFormatKey: 'alpha', ownerStoryType: 'HowTo', answeredAt: 'x' });

    expect(fixture.componentInstance.form.getRawValue()).toEqual({ formatKey: 'alpha', storyType: 'HowTo' });
  });

  it('lists formats by name, None of these last, and story types and the rule in plain words', () => {
    render(base);
    const formatOptions = Array.from(el().querySelectorAll('[data-testid="format-select"] option')).map(o => o.textContent!.trim());
    expect(formatOptions).toEqual(['Choose a format', 'Alpha', 'Zebra facts', 'None of these']);
    expect(el().querySelector('[data-testid="story-select"]')!.textContent).toContain('How-to');
    expect(el().textContent).toContain('Pick the first in this order: Fictional story, How-to.');
  });

  it('explains why an item can no longer be answered and shows no form', () => {
    render({ ...base, answerable: false, dropReason: 'TitleChanged', title: null });

    expect(el().querySelector('[data-testid="item-dropped"]')!.textContent).toContain('renamed');
    expect(el().querySelector('form')).toBeNull();
  });
});
