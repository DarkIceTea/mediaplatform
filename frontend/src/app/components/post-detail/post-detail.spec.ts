import { ComponentFixture, TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { PostDetail } from './post-detail';
import { PostService } from '../../services/post.service';
import { AuthService } from '../../services/auth.service';
import { CommentService } from '../../services/comment.service';
import { Post } from '../../models/post.models';

const post = (overrides: Partial<Post> = {}): Post => ({
  id: 'p1',
  title: 'Hello world',
  content: 'Body text',
  createdAt: '2026-01-01T00:00:00Z',
  author: { id: 'u1', userName: 'alice', displayName: 'Alice' },
  likesCount: 3,
  isLiked: false,
  ...overrides,
});

describe('PostDetail', () => {
  let fixture: ComponentFixture<PostDetail>;
  let component: PostDetail;
  let postService: { getPostById: ReturnType<typeof vi.fn>; toggleLike: ReturnType<typeof vi.fn> };
  const loggedIn = signal(true);

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async (routeId: string | null = 'p1') => {
    await TestBed.configureTestingModule({
      imports: [PostDetail],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap(routeId ? { id: routeId } : {}) } },
        },
        { provide: PostService, useValue: postService },
        {
          provide: AuthService,
          useValue: { isAuthenticated: computed(() => loggedIn()), currentUser: signal(null) },
        },
        { provide: CommentService, useValue: { getComments: () => of([]) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PostDetail);
    component = fixture.componentInstance;
    await fixture.whenStable();
  };

  beforeEach(() => {
    loggedIn.set(true);
    postService = { getPostById: vi.fn(() => of(post())), toggleLike: vi.fn() };
    vi.spyOn(window, 'alert').mockImplementation(() => {});
    vi.spyOn(console, 'error').mockImplementation(() => {});
  });

  afterEach(() => vi.restoreAllMocks());

  describe('loading', () => {
    it('loads the post from the route id and renders it', async () => {
      await setup();

      expect(postService.getPostById).toHaveBeenCalledWith('p1');
      expect(component.isLoading()).toBe(false);
      expect(el().querySelector('h1')?.textContent).toContain('Hello world');
      expect(el().querySelector('.like-btn .count')?.textContent).toContain('3');
      expect(el().querySelector('app-comments')).not.toBeNull();
    });

    it('shows "not found" when the request fails', async () => {
      postService.getPostById.mockReturnValue(throwError(() => new Error('404')));
      await setup();

      expect(component.isLoading()).toBe(false);
      expect(el().textContent).toContain('Post not found.');
    });

    it('does not request anything without a route id', async () => {
      await setup(null);
      expect(postService.getPostById).not.toHaveBeenCalled();
      expect(component.isLoading()).toBe(true);
    });

    it('disables the like button for anonymous users', async () => {
      loggedIn.set(false);
      await setup();
      expect((el().querySelector('.like-btn') as HTMLButtonElement).disabled).toBe(true);
    });
  });

  describe('optimistic like', () => {
    it('updates the signal immediately, before the server responds', async () => {
      await setup();
      const response = new Subject<{ isLiked: boolean; likesCount: number }>();
      postService.toggleLike.mockReturnValue(response);

      component.onToggleLike();

      expect(postService.toggleLike).toHaveBeenCalledWith('p1');
      expect(component.post()).toMatchObject({ isLiked: true, likesCount: 4 });
    });

    it('decrements immediately when un-liking', async () => {
      postService.getPostById.mockReturnValue(of(post({ isLiked: true, likesCount: 4 })));
      await setup();
      postService.toggleLike.mockReturnValue(new Subject());

      component.onToggleLike();

      expect(component.post()).toMatchObject({ isLiked: false, likesCount: 3 });
    });

    it('never lets the optimistic count go below zero', async () => {
      postService.getPostById.mockReturnValue(of(post({ isLiked: true, likesCount: 0 })));
      await setup();
      postService.toggleLike.mockReturnValue(new Subject());

      component.onToggleLike();

      expect(component.post()?.likesCount).toBe(0);
    });

    it('reconciles with the server state', async () => {
      await setup();
      postService.toggleLike.mockReturnValue(of({ isLiked: true, likesCount: 10 }));

      component.onToggleLike();
      await fixture.whenStable();

      expect(component.post()).toMatchObject({ isLiked: true, likesCount: 10 });
      expect(el().querySelector('.like-btn .count')?.textContent).toContain('10');
      expect(el().querySelector('.like-btn')?.classList).toContain('liked');
    });

    it('rolls back to the previous state on error and alerts', async () => {
      await setup();
      const before = component.post();
      const response = new Subject<{ isLiked: boolean; likesCount: number }>();
      postService.toggleLike.mockReturnValue(response);

      component.onToggleLike();
      expect(component.post()?.isLiked).toBe(true);
      response.error(new Error('offline'));

      expect(component.post()).toEqual(before);
      expect(window.alert).toHaveBeenCalled();
    });

    it('does nothing for anonymous users', async () => {
      await setup();
      loggedIn.set(false);

      component.onToggleLike();

      expect(postService.toggleLike).not.toHaveBeenCalled();
      expect(component.post()?.isLiked).toBe(false);
    });

    it('does nothing when no post is loaded', async () => {
      postService.getPostById.mockReturnValue(throwError(() => new Error('404')));
      await setup();

      component.onToggleLike();

      expect(postService.toggleLike).not.toHaveBeenCalled();
    });
  });
});
