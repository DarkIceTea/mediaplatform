import { TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import {
  ActivatedRouteSnapshot,
  provideRouter,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { firstValueFrom, Observable, Subject } from 'rxjs';
import { authGuard } from './auth.guard';
import { AuthService } from '../services/auth.service';

describe('authGuard', () => {
  const loggedIn = signal(false);
  let session: Subject<null>;

  const runGuard = () =>
    TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );

  const serialize = (tree: UrlTree) => TestBed.inject(Router).serializeUrl(tree);

  beforeEach(() => {
    loggedIn.set(false);
    session = new Subject<null>();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { isAuthenticated: computed(() => loggedIn()), restoreSession: () => session },
        },
      ],
    });
  });

  it('allows navigation for an authenticated user', () => {
    loggedIn.set(true);
    expect(runGuard()).toBe(true);
  });

  it('waits for the session restore and allows a restored user', async () => {
    const result = firstValueFrom(runGuard() as Observable<boolean | UrlTree>);

    loggedIn.set(true);
    session.next(null);
    session.complete();

    expect(await result).toBe(true);
  });

  it('waits for the session restore and redirects anonymous users to /login', async () => {
    const result = firstValueFrom(runGuard() as Observable<boolean | UrlTree>);

    session.next(null);
    session.complete();

    const tree = await result;
    expect(tree).toBeInstanceOf(UrlTree);
    expect(serialize(tree as UrlTree)).toBe('/login');
  });
});
