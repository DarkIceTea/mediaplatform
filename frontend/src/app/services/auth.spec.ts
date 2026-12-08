import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService } from './auth.service';
import { User } from '../models/auth.models';

const API = 'http://localhost:5000/api/auth';

const user: User = {
  id: 'u1',
  userName: 'alice',
  email: 'alice@example.com',
  displayName: 'Alice',
  createdAt: '2026-01-01T00:00:00Z',
};

describe('AuthService', () => {
  let service: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('starts unauthenticated', () => {
    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('does not request /me on construction (bootstrap calls restoreSession)', () => {
    http.expectNone(`${API}/me`);
  });

  it('restoreSession() GETs /me once and shares the answer', () => {
    const results: (User | null)[] = [];
    service.restoreSession().subscribe((u) => results.push(u));
    service.restoreSession().subscribe((u) => results.push(u));

    http.expectOne(`${API}/me`).flush(user);

    expect(results).toEqual([user, user]);
    expect(service.currentUser()).toEqual(user);

    service.restoreSession().subscribe((u) => results.push(u));
    http.expectNone(`${API}/me`);
    expect(results).toEqual([user, user, user]);
  });

  it('restoreSession() resolves to null without erroring on 401', () => {
    let result: User | null | undefined;
    let error: unknown;
    service.restoreSession().subscribe({ next: (u) => (result = u), error: (e) => (error = e) });

    http.expectOne(`${API}/me`).flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(result).toBeNull();
    expect(error).toBeUndefined();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('loadCurrentUser() GETs /me and stores the user', () => {
    let result: User | undefined;
    service.loadCurrentUser().subscribe((u) => (result = u));

    const req = http.expectOne(`${API}/me`);
    expect(req.request.method).toBe('GET');
    req.flush(user);

    expect(result).toEqual(user);
    expect(service.currentUser()).toEqual(user);
    expect(service.isAuthenticated()).toBe(true);
  });

  it('loadCurrentUser() leaves the user unset on 401', () => {
    service.loadCurrentUser().subscribe({ error: () => {} });
    http.expectOne(`${API}/me`).flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(service.currentUser()).toBeNull();
  });

  it('login() POSTs credentials, then loads the current user before completing', () => {
    const credentials = { email: 'alice@example.com', password: 'Secret123!' };
    let result: User | undefined;
    service.login(credentials).subscribe((u) => (result = u));

    const login = http.expectOne(`${API}/login`);
    expect(login.request.method).toBe('POST');
    expect(login.request.body).toEqual(credentials);
    login.flush({ userName: 'alice', email: user.email, displayName: 'Alice' });

    expect(service.currentUser()).toBeNull();
    expect(result).toBeUndefined();
    http.expectOne({ method: 'GET', url: `${API}/me` }).flush(user);
    expect(service.currentUser()).toEqual(user);
    expect(result).toEqual(user);
  });

  it('login() does not load the user when the request fails', () => {
    let error: unknown;
    service.login({ email: 'x@y.z', password: 'bad' }).subscribe({ error: (e) => (error = e) });

    http
      .expectOne(`${API}/login`)
      .flush('Invalid credentials', { status: 401, statusText: 'Unauthorized' });

    expect(error).toBeTruthy();
    http.expectNone(`${API}/me`);
    expect(service.isAuthenticated()).toBe(false);
  });

  it('register() POSTs the request, then loads the current user', () => {
    const request = {
      userName: 'alice',
      email: user.email,
      displayName: 'Alice',
      password: 'Secret123!',
    };
    service.register(request).subscribe();

    const register = http.expectOne(`${API}/register`);
    expect(register.request.method).toBe('POST');
    expect(register.request.body).toEqual(request);
    register.flush({ userName: 'alice', email: user.email, displayName: 'Alice' });

    http.expectOne(`${API}/me`).flush(user);
    expect(service.currentUser()).toEqual(user);
  });

  it('logout() POSTs /logout, then clears the user', () => {
    service.currentUser.set(user);
    const removeItem = vi.spyOn(Storage.prototype, 'removeItem');
    let completed = false;

    service.logout().subscribe({ complete: () => (completed = true) });

    const req = http.expectOne(`${API}/logout`);
    expect(req.request.method).toBe('POST');
    expect(service.currentUser()).toEqual(user);
    req.flush(null);

    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(completed).toBe(true);
    expect(removeItem).not.toHaveBeenCalled();
    removeItem.mockRestore();
  });

  it('logout() still clears the user when the request fails', () => {
    service.currentUser.set(user);
    let error: unknown;
    let completed = false;

    service.logout().subscribe({ error: (e) => (error = e), complete: () => (completed = true) });
    http.expectOne(`${API}/logout`).flush(null, { status: 503, statusText: 'Unavailable' });

    expect(error).toBeUndefined();
    expect(completed).toBe(true);
    expect(service.currentUser()).toBeNull();
  });
});
