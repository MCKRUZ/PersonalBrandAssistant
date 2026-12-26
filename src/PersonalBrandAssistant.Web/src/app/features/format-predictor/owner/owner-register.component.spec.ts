import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { OwnerRegisterComponent, REGISTER_FAILED } from './owner-register.component';
import { OwnerChannelsService } from './owner.service';
import { OwnerChannel } from './owner.model';
import { FORMATS, channel } from './owner.testing';

// Registration locks odds that can never be changed, so the form must send exactly what the owner chose, and a refusal
// must show the server's own reason (posted already, in the study, not approved) rather than a vague failure.
describe('OwnerRegisterComponent', () => {
  let fixture: ComponentFixture<OwnerRegisterComponent>;
  let service: jasmine.SpyObj<OwnerChannelsService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const q = (id: string) => el().querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
  const all = (id: string) => Array.from(el().querySelectorAll(`[data-testid="${id}"]`)).map(e => e.textContent?.trim());

  function render(formats = FORMATS.filter(f => f.isActive)): void {
    service = jasmine.createSpyObj<OwnerChannelsService>('OwnerChannelsService', ['register']);
    TestBed.configureTestingModule({ imports: [OwnerRegisterComponent], providers: [{ provide: OwnerChannelsService, useValue: service }] });
    fixture = TestBed.createComponent(OwnerRegisterComponent);
    fixture.componentRef.setInput('formats', formats);
    fixture.componentRef.setInput('registerNote', 'Your 60 days start now.');
    fixture.componentRef.setInput('synthetic', true);
    fixture.detectChanges();
  }

  function type(value: string): void {
    const input = q('owner-channel-id') as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit(): void {
    (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }

  it('should say the 60 days start now, and refuse a malformed channel ID before asking the server', () => {
    render();
    expect(q('owner-register-note')?.textContent).toContain('Your 60 days start now.');
    type('UC has spaces');
    expect(q('owner-id-error')).not.toBeNull();
    expect((q('owner-register-button') as HTMLButtonElement).disabled).toBeTrue();
    submit();
    expect(service.register).not.toHaveBeenCalled();
  });

  // The message must follow the ID as it is edited, both ways, or a fixed ID keeps an old complaint.
  it('should show the ID message only while the ID is wrong', () => {
    render();
    type('UC12');
    expect(q('owner-id-error')).toBeNull();
    type('UC12 x');
    expect(q('owner-id-error')).not.toBeNull();
    type('UC12');
    expect(q('owner-id-error')).toBeNull();
    expect((q('owner-register-button') as HTMLButtonElement).disabled).toBeFalse();
  });

  // YouTube Studio's copy button can bring a trailing space along; that is still the right ID.
  it('should accept an ID pasted with spaces around it and send it trimmed', () => {
    render();
    service.register.and.returnValue(of(channel()));
    type('  FIXTURE_UCpasted ');
    expect(q('owner-id-error')).toBeNull();
    submit();
    expect(service.register.calls.mostRecent().args[0].channelId).toBe('FIXTURE_UCpasted');
  });

  it('should say why nothing can be registered while no format is active', () => {
    render([]);
    expect(q('owner-no-formats')).not.toBeNull();
    expect((q('owner-register-button') as HTMLButtonElement).disabled).toBeTrue();
  });

  it('should send the trimmed ID, the chosen format and length, then clear the ID and hand the channel up', () => {
    render();
    let handed: OwnerChannel | null = null;
    fixture.componentInstance.registered.subscribe(c => (handed = c));
    service.register.and.returnValue(of(channel()));
    type('FIXTURE_UCnew');
    (q('owner-format') as HTMLSelectElement).value = 'fmt-sleep';
    q('owner-format')!.dispatchEvent(new Event('change'));
    q('owner-length-Shorts')!.click();
    submit();
    expect(service.register).toHaveBeenCalledOnceWith({ channelId: 'FIXTURE_UCnew', formatId: 'fmt-sleep', plannedLength: 'Shorts' });
    expect(handed).not.toBeNull();
    expect((q('owner-channel-id') as HTMLInputElement).value).toBe('');
  });

  it('should show every reason the server gives for refusing', () => {
    render();
    service.register.and.returnValue(throwError(() => new HttpErrorResponse({
      status: 400, error: ['This channel has already posted.', 'No channel in this format has finished at 10,000 views yet.'] })));
    type('FIXTURE_UCposted');
    submit();
    expect(all('owner-refusal')).toEqual(['This channel has already posted.', 'No channel in this format has finished at 10,000 views yet.']);
  });

  it('should show a conflict\'s sentence, and nothing of an unexpected error', () => {
    render();
    service.register.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: 'This channel is already registered.' })));
    type('FIXTURE_UCtwice');
    submit();
    expect(all('owner-refusal')).toEqual(['This channel is already registered.']);

    service.register.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500, error: 'System.Exception at Foo.Bar()' })));
    submit();
    expect(all('owner-refusal')).toEqual([REGISTER_FAILED]);
  });
});
