// src/app/services/auth.service.ts
import { Injectable, inject, signal, computed } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, of } from 'rxjs';
import { catchError, map, shareReplay, switchMap, tap } from 'rxjs/operators';
import { AuthResponse, LoginRequest, RegisterRequest, User } from '../models/auth.models';

@Injectable({
  providedIn: 'root'
})
export class AuthService {
  private http = inject(HttpClient);

  private apiUrl = 'http://localhost:5000/api/auth';

  currentUser = signal<User | null>(null);
  isAuthenticated = computed(() => !!this.currentUser());

  private session$?: Observable<User | null>;

  /**
   * Restores the session from the HttpOnly `jwt` cookie by calling `/me` once per app load.
   * Started at bootstrap (app.config.ts) and awaited by `authGuard`, so a page reload on a
   * guarded route doesn't redirect to /login before the answer arrives. Never errors:
   * 401 (no or expired cookie) and network failures resolve to `null`.
   */
  restoreSession(): Observable<User | null> {
    this.session$ ??= this.loadCurrentUser().pipe(
      catchError(() => of(null)),
      shareReplay(1)
    );
    return this.session$;
  }

  register(credentials: RegisterRequest): Observable<User> {
    return this.http.post<AuthResponse>(`${this.apiUrl}/register`, credentials).pipe(
      switchMap(() => this.loadCurrentUser())
    );
  }

  login(credentials: LoginRequest): Observable<User> {
    return this.http.post<AuthResponse>(`${this.apiUrl}/login`, credentials).pipe(
      switchMap(() => this.loadCurrentUser())
    );
  }

  loadCurrentUser(): Observable<User> {
    return this.http.get<User>(`${this.apiUrl}/me`).pipe(
      tap(user => this.currentUser.set(user))
    );
  }

  /**
   * Asks Identity.Api to expire the HttpOnly cookie (JS can't remove it), then clears local state.
   * Local state is cleared even if the request fails, so the UI never stays logged in.
   */
  logout(): Observable<void> {
    return this.http.post(`${this.apiUrl}/logout`, null).pipe(
      catchError(() => of(null)),
      tap(() => this.currentUser.set(null)),
      map(() => undefined)
    );
  }
}
