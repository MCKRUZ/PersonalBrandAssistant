import { HttpContextToken, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { MessageService } from 'primeng/api';
import { catchError, throwError } from 'rxjs';

/** Set on a request whose screen says itself what went wrong. */
export const SHOWS_OWN_ERRORS = new HttpContextToken<boolean>(() => false);

export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.context.get(SHOWS_OWN_ERRORS)) return next(req);
  const messageService = inject(MessageService);

  return next(req).pipe(
    catchError((error) => {
      const status = error.status;
      let detail = 'An unexpected error occurred';

      if (status === 0) {
        detail = 'Unable to reach the server — check your connection';
      } else if (status === 400) {
        detail = error.error?.detail ?? 'Validation error';
      } else if (status === 401) {
        detail = 'API key invalid or missing';
      } else if (status === 404) {
        detail = 'Resource not found';
      } else if (status === 409) {
        detail = 'Conflict — data was modified by another request';
      } else if (status === 502 || status === 504) {
        // The web server stopped waiting. Publishing a video outlasts it, and trying again would post twice.
        detail = 'The server did not answer in time. It may still be working, so check before you do it again';
      } else if (status >= 500) {
        detail = 'Server error — please try again';
      }

      messageService.add({
        severity: 'error',
        summary: `Error ${status}`,
        detail,
      });

      return throwError(() => error);
    })
  );
};
