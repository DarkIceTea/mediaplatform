import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { credentialsInterceptor } from './credentials.intersceptor';
import { appConfig } from '../app.config';

describe('credentialsInterceptor', () => {
  let client: HttpClient;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([credentialsInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    client = TestBed.inject(HttpClient);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('adds withCredentials to GET requests', () => {
    client.get('http://localhost:5000/api/posts').subscribe();
    const req = http.expectOne('http://localhost:5000/api/posts');
    expect(req.request.withCredentials).toBe(true);
  });

  it('adds withCredentials to POST requests and keeps the body/headers', () => {
    client
      .post(
        'http://localhost:5000/api/auth/login',
        { email: 'a@b.c' },
        { headers: { 'X-Test': '1' } },
      )
      .subscribe();
    const req = http.expectOne('http://localhost:5000/api/auth/login');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({ email: 'a@b.c' });
    expect(req.request.headers.get('X-Test')).toBe('1');
  });

  it('forces withCredentials even when the caller disabled it', () => {
    client.get('http://localhost:5000/api/videos', { withCredentials: false }).subscribe();
    expect(http.expectOne('http://localhost:5000/api/videos').request.withCredentials).toBe(true);
  });

  it('passes the response through untouched', () => {
    let result: unknown;
    client.get('http://localhost:5000/api/auth/me').subscribe((r) => (result = r));
    http.expectOne('http://localhost:5000/api/auth/me').flush({ id: 'u1' });
    expect(result).toEqual({ id: 'u1' });
  });
});

describe('credentialsInterceptor in appConfig', () => {
  // app.config.ts registers provideHttpClient() twice; make sure the interceptor still applies.
  it('is effective with the real application providers', () => {
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);

    TestBed.inject(HttpClient).get('http://localhost:5000/api/posts').subscribe();

    expect(http.expectOne('http://localhost:5000/api/posts').request.withCredentials).toBe(true);
    // The app initializer restores the session on bootstrap; it must send the cookie too.
    expect(http.expectOne('http://localhost:5000/api/auth/me').request.withCredentials).toBe(true);
    http.verify();
  });
});
