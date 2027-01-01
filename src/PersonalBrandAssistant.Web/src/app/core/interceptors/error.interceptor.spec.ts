import { TestBed } from '@angular/core/testing';
import { HttpClient, HttpContext, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MessageService } from 'primeng/api';
import { SHOWS_OWN_ERRORS, errorInterceptor } from './error.interceptor';

describe('errorInterceptor', () => {
  let toast: jasmine.SpyObj<MessageService>;

  beforeEach(() => {
    toast = jasmine.createSpyObj('MessageService', ['add']);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        { provide: MessageService, useValue: toast },
      ],
    });
  });

  /** Returns the message shown, and checks that the caller still gets the error. */
  function failWith(status: number, context = new HttpContext()): string | undefined {
    const failed = jasmine.createSpy('error');
    TestBed.inject(HttpClient).post('/api/x', {}, { context }).subscribe({ error: failed });
    TestBed.inject(HttpTestingController).expectOne('/api/x').flush(null, { status, statusText: 'Error' });
    expect(failed).toHaveBeenCalled();
    return toast.add.calls.mostRecent()?.args[0].detail;
  }

  it('suggests trying again after a server error', () => {
    expect(failWith(500)).toContain('please try again');
  });

  // Publishing a video outlasts the web server's patience, and trying again would post it twice.
  for (const status of [502, 504]) {
    it(`does not suggest trying again after ${status}, because the server may still be working`, () => {
      const message = failWith(status);
      expect(message).toContain('may still be working');
      expect(message).not.toContain('please try again');
    });
  }

  it('stays quiet when the screen reports the error itself', () => {
    expect(failWith(500, new HttpContext().set(SHOWS_OWN_ERRORS, true))).toBeUndefined();
  });
});
