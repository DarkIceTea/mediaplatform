import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { Login } from './login';
import { AuthService } from '../../services/auth.service';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;
  let auth: { login: ReturnType<typeof vi.fn>; register: ReturnType<typeof vi.fn> };
  let navigate: ReturnType<typeof vi.spyOn>;

  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    auth = { login: vi.fn(), register: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
    }).compileComponents();

    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('renders the login form by default', () => {
    expect(el().querySelector('h2')?.textContent).toContain('Log in to your account');
    expect(el().querySelector('input[name="userName"]')).toBeNull();
    expect(el().querySelector('button[type="submit"]')?.textContent).toContain('Log in');
  });

  it('switches to sign-up mode when the toggle link is clicked', async () => {
    (el().querySelector('.toggle-link') as HTMLElement).click();
    await fixture.whenStable();

    expect(component.isRegister).toBe(true);
    expect(el().querySelector('h2')?.textContent).toContain('Sign up');
    expect(el().querySelector('input[name="userName"]')).not.toBeNull();
    expect(el().querySelector('input[name="displayName"]')).not.toBeNull();
  });

  it('logs in with email/password and navigates to /posts', () => {
    auth.login.mockReturnValue(of({}));
    component.email = 'alice@example.com';
    component.password = 'Secret123!';

    component.onSubmit();

    expect(auth.login).toHaveBeenCalledWith({ email: 'alice@example.com', password: 'Secret123!' });
    expect(auth.register).not.toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(['/posts']);
  });

  it('submits through the form element', async () => {
    auth.login.mockReturnValue(of({}));
    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    expect(auth.login).toHaveBeenCalled();
  });

  it('registers with all fields in sign-up mode', () => {
    auth.register.mockReturnValue(of({}));
    component.isRegister = true;
    component.userName = 'alice';
    component.displayName = 'Alice';
    component.email = 'alice@example.com';
    component.password = 'Secret123!';

    component.onSubmit();

    expect(auth.register).toHaveBeenCalledWith({
      userName: 'alice',
      email: 'alice@example.com',
      displayName: 'Alice',
      password: 'Secret123!',
    });
    expect(navigate).toHaveBeenCalledWith(['/posts']);
  });

  it('sets the backend error message on failed login', () => {
    auth.login.mockReturnValue(
      throwError(() => new HttpErrorResponse({ status: 401, error: 'Invalid email or password' })),
    );

    component.onSubmit();

    expect(component.errorMessage()).toBe('Invalid email or password');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('renders a synchronous error raised during the submit event', async () => {
    auth.login.mockReturnValue(
      throwError(() => new HttpErrorResponse({ status: 401, error: 'Invalid email or password' })),
    );

    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();

    expect(el().querySelector('.error')?.textContent).toContain('Invalid email or password');
  });

  it('renders the error message after an asynchronous login failure', async () => {
    // The real case: the HTTP error arrives after the submit event, outside any template event.
    const failure = new Subject<never>();
    auth.login.mockReturnValue(failure);

    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    expect(el().querySelector('.error')).toBeNull();

    failure.error(new HttpErrorResponse({ status: 401, error: 'Invalid email or password' }));
    await fixture.whenStable();

    expect(el().querySelector('.error')?.textContent).toContain('Invalid email or password');
  });

  it('joins validation errors on failed sign-up', () => {
    auth.register.mockReturnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: { errors: { Email: ['Email is taken.'], Password: ['Too short.'] } },
          }),
      ),
    );
    component.isRegister = true;

    component.onSubmit();

    expect(component.errorMessage()).toBe('Email is taken. Too short.');
  });

  it('falls back to a generic message for unreadable errors', () => {
    auth.login.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.onSubmit();
    expect(component.errorMessage()).toBe('Login failed');

    auth.register.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.isRegister = true;
    component.onSubmit();
    expect(component.errorMessage()).toBe('Sign up failed');
  });

  it('clears the previous error on a new submit', () => {
    component.errorMessage.set('old error');
    auth.login.mockReturnValue(of({}));
    component.onSubmit();
    expect(component.errorMessage()).toBe('');
  });
});
