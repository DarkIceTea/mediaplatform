import { HttpErrorResponse } from '@angular/common/http';
import { getErrorMessage } from './http-error';

const httpError = (error: unknown) => new HttpErrorResponse({ status: 400, error });

describe('getErrorMessage', () => {
  it('returns a plain-string body', () => {
    expect(getErrorMessage(httpError('User with same email already exists'), 'fallback')).toBe(
      'User with same email already exists',
    );
  });

  it('joins ValidationProblemDetails field errors', () => {
    const body = {
      title: 'One or more validation errors occurred.',
      errors: { email: ['Bad email.'], password: ['Too short.'] },
    };
    expect(getErrorMessage(httpError(body), 'fallback')).toBe('Bad email. Too short.');
  });

  it('uses ProblemDetails detail, then title', () => {
    expect(getErrorMessage(httpError({ title: 'T', detail: 'D' }), 'fallback')).toBe('D');
    expect(getErrorMessage(httpError({ title: 'T' }), 'fallback')).toBe('T');
  });

  it('falls back for empty or non-HTTP errors', () => {
    expect(getErrorMessage(httpError(null), 'fallback')).toBe('fallback');
    expect(getErrorMessage(new Error('boom'), 'fallback')).toBe('fallback');
  });
});
