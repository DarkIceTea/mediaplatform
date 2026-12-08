import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs/operators';
import { AuthService } from '../services/auth.service';

export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (auth.isAuthenticated()) {
    return true;
  }

  // After a page reload the /me request may still be in flight: wait for it, then decide.
  // Read the signal, not the emitted value: the cached first answer may predate a later login.
  return auth
    .restoreSession()
    .pipe(map(() => (auth.isAuthenticated() ? true : router.createUrlTree(['/login']))));
};
