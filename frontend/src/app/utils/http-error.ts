import { HttpErrorResponse } from '@angular/common/http';

/**
 * Turns a backend error into one readable line.
 * Handles a plain-string body, ASP.NET ValidationProblemDetails ({ errors: { field: [msg] } })
 * and ProblemDetails ({ title / detail }).
 */
export function getErrorMessage(err: unknown, fallback: string): string {
  const body = err instanceof HttpErrorResponse ? err.error : undefined;

  if (typeof body === 'string' && body.trim()) return body;

  if (body && typeof body === 'object') {
    const errors = (body as { errors?: Record<string, string[]> }).errors;
    if (errors) {
      const messages = Object.values(errors).flat().filter(Boolean);
      if (messages.length) return messages.join(' ');
    }
    const { detail, title } = body as { detail?: string; title?: string };
    if (detail) return detail;
    if (title) return title;
  }

  return fallback;
}
