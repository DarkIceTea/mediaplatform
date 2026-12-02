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

  // Documents current behaviour: the constructor calls loadCurrentUser() without subscribing,
  // so no /me request is made and the session is not restored after a page reload.
  it('does not request /me on construction (constructor never subscribes)', () => {
    http.expectNone(`${API}/me`);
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

  it('login() POSTs credentials, then loads the current user', () => {
    const credentials = { email: 'alice@example.com', password: 'Secret123!' };
    service.login(credentials).subscribe();

    const login = http.expectOne(`${API}/login`);
    expect(login.request.method).toBe('POST');
    expect(login.request.body).toEqual(credentials);
    login.flush({ userName: 'alice', email: user.email, displayName: 'Alice' });

    expect(service.currentUser()).toBeNull();
    http.expectOne({ method: 'GET', url: `${API}/me` }).flush(user);
    expect(service.currentUser()).toEqual(user);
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

  it('logout() clears the user locally without calling the backend', () => {
    service.currentUser.set(user);
    const removeItem = vi.spyOn(Storage.prototype, 'removeItem');

    service.logout();

    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(removeItem).toHaveBeenCalledWith('token');
    // No /api/auth/logout request: the HttpOnly cookie survives (see frontend/CLAUDE.md).
    http.expectNone(`${API}/logout`);
    removeItem.mockRestore();
  });
});
