import { TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app';
import { AuthService } from './services/auth.service';
import { routes } from './app.routes';

describe('AppComponent', () => {
  beforeEach(async () => {
    const currentUser = signal(null);
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { currentUser, isAuthenticated: computed(() => !!currentUser()) },
        },
      ],
    }).compileComponents();
  });

  it('renders the navbar and a router outlet', async () => {
    const fixture = TestBed.createComponent(AppComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    expect(el.querySelector('app-navbar')).not.toBeNull();
    expect(el.querySelector('main.container router-outlet')).not.toBeNull();
  });
});

describe('app routes', () => {
  const guarded = routes.filter((r) => r.canActivate?.length).map((r) => r.path);

  it('redirects the root to /posts', () => {
    expect(routes.find((r) => r.path === '')).toMatchObject({
      redirectTo: 'posts',
      pathMatch: 'full',
    });
  });

  it('protects create/upload/chat pages with the auth guard', () => {
    expect(guarded).toEqual(['posts/create', 'videos/upload', 'chat']);
  });

  it('declares static paths before their :id siblings', () => {
    const paths = routes.map((r) => r.path);
    expect(paths.indexOf('posts/create')).toBeLessThan(paths.indexOf('posts/:id'));
    expect(paths.indexOf('videos/upload')).toBeLessThan(paths.indexOf('videos/:id'));
  });
});
