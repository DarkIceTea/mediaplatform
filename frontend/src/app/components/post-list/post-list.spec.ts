import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { PostList } from './post-list';
import { PostService } from '../../services/post.service';
import { PagedResult, Post } from '../../models/post.models';

const post = (id: string, overrides: Partial<Post> = {}): Post => ({
  id,
  title: `Post ${id}`,
  content: 'x'.repeat(200),
  createdAt: '2026-01-01T00:00:00Z',
  author: { id: 'u1', userName: 'alice', displayName: 'Alice' },
  likesCount: 0,
  isLiked: false,
  ...overrides,
});

describe('PostList', () => {
  let fixture: ComponentFixture<PostList>;
  let component: PostList;
  let getPosts: ReturnType<typeof vi.fn>;

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async () => {
    await TestBed.configureTestingModule({
      imports: [PostList],
      providers: [provideRouter([]), { provide: PostService, useValue: { getPosts } }],
    }).compileComponents();

    fixture = TestBed.createComponent(PostList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  };

  it('shows a loading state until posts arrive', async () => {
    const response = new Subject<PagedResult<Post>>();
    getPosts = vi.fn(() => response);
    await setup();

    expect(el().querySelector('.status')?.textContent).toContain('Loading posts');

    response.next({ items: [post('1')], totalCount: 1, page: 1, pageSize: 10 });
    await fixture.whenStable();
    expect(component.isLoading()).toBe(false);
    expect(el().querySelector('.status')).toBeNull();
  });

  it('renders post cards with a truncated excerpt', async () => {
    getPosts = vi.fn(() =>
      of({
        items: [post('1', { coverImageUrl: 'http://img/1.png' }), post('2')],
        totalCount: 2,
        page: 1,
        pageSize: 10,
      }),
    );
    await setup();

    expect(getPosts).toHaveBeenCalledWith();
    const cards = el().querySelectorAll('.post-card');
    expect(cards.length).toBe(2);
    expect(cards[0].querySelector('h2')?.textContent).toBe('Post 1');
    expect(cards[0].querySelector('img')?.getAttribute('src')).toBe('http://img/1.png');
    expect(cards[1].querySelector('img')).toBeNull();
    expect(cards[0].querySelector('.excerpt')?.textContent).toBe('x'.repeat(120) + '...');
  });

  it('shows the empty state when there are no posts', async () => {
    getPosts = vi.fn(() => of({ items: [], totalCount: 0, page: 1, pageSize: 10 }));
    await setup();
    expect(el().querySelector('.empty')?.textContent).toContain('No posts yet.');
  });

  it('stops loading on error', async () => {
    getPosts = vi.fn(() => throwError(() => new Error('500')));
    await setup();
    expect(component.isLoading()).toBe(false);
    expect(component.posts()).toEqual([]);
  });
});
