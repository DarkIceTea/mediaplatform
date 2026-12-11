import { of } from 'rxjs';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { provideRouter, Router } from '@angular/router';
import { Navbar } from './navbar';
import { AuthService } from '../../services/auth.service';
import { User } from '../../models/auth.models';

describe('Navbar', () => {
  let fixture: ComponentFixture<Navbar>;
  const currentUser = signal<User | null>(null);
  const logout = vi.fn(() => {
    currentUser.set(null);
    return of(undefined);
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const links = () => [...el().querySelectorAll('a')].map((a) => a.getAttribute('href'));

  beforeEach(async () => {
    currentUser.set(null);
    logout.mockClear();

    await TestBed.configureTestingModule({
      imports: [Navbar],
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { currentUser, isAuthenticated: computed(() => !!currentUser()), logout },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Navbar);
    await fixture.whenStable();
  });

  it('shows public links and a login link for anonymous users', () => {
    expect(links()).toEqual(['/videos', '/posts', '/login']);
    expect(el().querySelector('.btn-logout')).toBeNull();
  });

  it('shows authenticated links and the display name when logged in', async () => {
    currentUser.set({
      id: 'u1',
      userName: 'alice',
      email: 'a@b.c',
      displayName: 'Alice',
      createdAt: '',
    });
    await fixture.whenStable();

    expect(links()).toEqual(['/videos', '/posts', '/chat', '/videos/upload', '/posts/create']);
    expect(el().querySelector('.user-info')?.textContent).toContain('Alice');
  });

  it('logs out and navigates to /login', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    currentUser.set({ id: 'u1', userName: 'a', email: 'a@b.c', displayName: 'A', createdAt: '' });
    await fixture.whenStable();

    (el().querySelector('.btn-logout') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(logout).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith(['/login']);
    expect(el().querySelector('.btn-login')).not.toBeNull();
  });
});
