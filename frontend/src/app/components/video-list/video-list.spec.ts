import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { VideoList } from './video-list';
import { VideoService } from '../../services/video.service';
import { VideoItem } from '../../models/video.models';

const video = (id: string, overrides: Partial<VideoItem> = {}): VideoItem => ({
  id,
  title: `Video ${id}`,
  videoUrl: `http://minio/${id}.mp4`,
  durationSeconds: 125,
  viewsCount: 10,
  createdAt: '2026-01-01T00:00:00Z',
  author: { id: 'u1', userName: 'alice', displayName: 'Alice' },
  likesCount: 0,
  isLiked: false,
  ...overrides,
});

describe('VideoList', () => {
  let fixture: ComponentFixture<VideoList>;
  let component: VideoList;
  let getVideos: ReturnType<typeof vi.fn>;

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async () => {
    await TestBed.configureTestingModule({
      imports: [VideoList],
      providers: [provideRouter([]), { provide: VideoService, useValue: { getVideos } }],
    }).compileComponents();

    fixture = TestBed.createComponent(VideoList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  };

  it('renders video cards with duration and a placeholder thumbnail', async () => {
    getVideos = vi.fn(() =>
      of({
        items: [video('1', { thumbnailUrl: 'http://minio/1.jpg' }), video('2')],
        totalCount: 2,
        page: 1,
        pageSize: 12,
      }),
    );
    await setup();

    const cards = el().querySelectorAll('.video-card');
    expect(cards.length).toBe(2);
    expect(cards[0].querySelector('.title')?.textContent).toBe('Video 1');
    expect(cards[0].querySelector('.duration-badge')?.textContent).toBe('2:05');
    expect(cards[0].querySelector('img')?.getAttribute('src')).toBe('http://minio/1.jpg');
    expect(cards[1].querySelector('img')?.getAttribute('src')).toContain('placehold.co');
  });

  it('shows the empty state when there are no videos', async () => {
    getVideos = vi.fn(() => of({ items: [], totalCount: 0, page: 1, pageSize: 12 }));
    await setup();
    expect(el().querySelector('.empty')?.textContent).toContain('No videos yet.');
  });

  it('stops loading on error', async () => {
    getVideos = vi.fn(() => throwError(() => new Error('500')));
    await setup();
    expect(component.isLoading()).toBe(false);
  });

  it('formatDuration() pads seconds and floors fractions', async () => {
    getVideos = vi.fn(() => of({ items: [], totalCount: 0, page: 1, pageSize: 12 }));
    await setup();

    expect(component.formatDuration(0)).toBe('0:00');
    expect(component.formatDuration(9)).toBe('0:09');
    expect(component.formatDuration(65.7)).toBe('1:05');
    expect(component.formatDuration(3600)).toBe('60:00');
  });
});
