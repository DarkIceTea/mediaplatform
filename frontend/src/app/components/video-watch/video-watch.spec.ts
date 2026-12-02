import { ComponentFixture, TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { VideoWatch } from './video-watch';
import { VideoService } from '../../services/video.service';
import { AuthService } from '../../services/auth.service';
import { CommentService } from '../../services/comment.service';
import { VideoItem } from '../../models/video.models';

const video = (overrides: Partial<VideoItem> = {}): VideoItem => ({
  id: 'v1',
  title: 'My clip',
  description: 'A short clip',
  videoUrl: 'http://minio/videos/v1.mp4',
  thumbnailUrl: 'http://minio/thumbs/v1.jpg',
  durationSeconds: 65,
  viewsCount: 42,
  createdAt: '2026-01-01T00:00:00Z',
  author: { id: 'u1', userName: 'alice', displayName: 'Alice' },
  likesCount: 7,
  isLiked: false,
  ...overrides,
});

describe('VideoWatch', () => {
  let fixture: ComponentFixture<VideoWatch>;
  let component: VideoWatch;
  let videoService: {
    getVideoById: ReturnType<typeof vi.fn>;
    toggleLike: ReturnType<typeof vi.fn>;
  };
  const loggedIn = signal(true);

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async (routeId: string | null = 'v1') => {
    await TestBed.configureTestingModule({
      imports: [VideoWatch],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap(routeId ? { id: routeId } : {}) } },
        },
        { provide: VideoService, useValue: videoService },
        {
          provide: AuthService,
          useValue: { isAuthenticated: computed(() => loggedIn()), currentUser: signal(null) },
        },
        { provide: CommentService, useValue: { getComments: () => of([]) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(VideoWatch);
    component = fixture.componentInstance;
    await fixture.whenStable();
  };

  beforeEach(() => {
    loggedIn.set(true);
    videoService = { getVideoById: vi.fn(() => of(video())), toggleLike: vi.fn() };
    vi.spyOn(window, 'alert').mockImplementation(() => {});
    vi.spyOn(console, 'error').mockImplementation(() => {});
  });

  afterEach(() => vi.restoreAllMocks());

  describe('loading', () => {
    it('loads the video from the route id and renders the player', async () => {
      await setup();

      expect(videoService.getVideoById).toHaveBeenCalledWith('v1');
      expect(el().querySelector('.video-title')?.textContent).toContain('My clip');
      expect(el().querySelector('source')?.getAttribute('src')).toBe('http://minio/videos/v1.mp4');
      expect(el().querySelector('.description-box')?.textContent).toContain('A short clip');
      expect(el().querySelector('app-comments')).not.toBeNull();
    });

    it('hides the description box when there is no description', async () => {
      videoService.getVideoById.mockReturnValue(of(video({ description: undefined })));
      await setup();
      expect(el().querySelector('.description-box')).toBeNull();
    });

    it('shows "not found" when the request fails', async () => {
      videoService.getVideoById.mockReturnValue(throwError(() => new Error('404')));
      await setup();
      expect(component.isLoading()).toBe(false);
      expect(el().textContent).toContain('Video not found.');
    });

    it('does not request anything without a route id', async () => {
      await setup(null);
      expect(videoService.getVideoById).not.toHaveBeenCalled();
    });
  });

  describe('optimistic like', () => {
    it('updates the signal immediately, before the server responds', async () => {
      await setup();
      videoService.toggleLike.mockReturnValue(new Subject());

      component.onToggleLike();

      expect(videoService.toggleLike).toHaveBeenCalledWith('v1');
      expect(component.video()).toMatchObject({ isLiked: true, likesCount: 8 });
    });

    it('decrements immediately when un-liking, never below zero', async () => {
      videoService.getVideoById.mockReturnValue(of(video({ isLiked: true, likesCount: 0 })));
      await setup();
      videoService.toggleLike.mockReturnValue(new Subject());

      component.onToggleLike();

      expect(component.video()).toMatchObject({ isLiked: false, likesCount: 0 });
    });

    it('reconciles with the server state', async () => {
      await setup();
      videoService.toggleLike.mockReturnValue(of({ isLiked: true, likesCount: 20 }));

      component.onToggleLike();
      await fixture.whenStable();

      expect(component.video()).toMatchObject({ isLiked: true, likesCount: 20 });
      expect(el().querySelector('.like-btn .count')?.textContent).toContain('20');
    });

    it('rolls back to the previous state on error and alerts', async () => {
      await setup();
      const before = component.video();
      const response = new Subject<{ isLiked: boolean; likesCount: number }>();
      videoService.toggleLike.mockReturnValue(response);

      component.onToggleLike();
      response.error(new Error('offline'));

      expect(component.video()).toEqual(before);
      expect(window.alert).toHaveBeenCalled();
    });

    it('does nothing for anonymous users', async () => {
      loggedIn.set(false);
      await setup();

      component.onToggleLike();

      expect(videoService.toggleLike).not.toHaveBeenCalled();
      expect((el().querySelector('.like-btn') as HTMLButtonElement).disabled).toBe(true);
    });
  });
});
