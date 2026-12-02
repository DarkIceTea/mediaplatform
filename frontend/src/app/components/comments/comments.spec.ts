import { ComponentFixture, TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { config as rxjsConfig, of, throwError } from 'rxjs';
import { Comments } from './comments';
import { CommentService } from '../../services/comment.service';
import { AuthService } from '../../services/auth.service';
import { CommentItem } from '../../models/comment.models';

const comment = (overrides: Partial<CommentItem> = {}): CommentItem => ({
  id: 'c1',
  text: 'First!',
  createdAt: '2026-01-01T00:00:00Z',
  author: { id: 'u1', userName: 'alice', displayName: 'Alice' },
  replies: [],
  ...overrides,
});

describe('Comments', () => {
  let fixture: ComponentFixture<Comments>;
  let component: Comments;
  let commentService: {
    getComments: ReturnType<typeof vi.fn>;
    createComment: ReturnType<typeof vi.fn>;
  };
  const loggedIn = signal(true);

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async (inputs: { postId?: string; videoId?: string }) => {
    await TestBed.configureTestingModule({
      imports: [Comments],
      providers: [
        provideRouter([]),
        { provide: CommentService, useValue: commentService },
        {
          provide: AuthService,
          useValue: { isAuthenticated: computed(() => loggedIn()), currentUser: signal(null) },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Comments);
    component = fixture.componentInstance;
    for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value);
    await fixture.whenStable();
  };

  beforeEach(() => {
    loggedIn.set(true);
    commentService = {
      getComments: vi.fn(() => of([comment()])),
      createComment: vi.fn(),
    };
  });

  afterEach(() => vi.restoreAllMocks());

  describe('loading', () => {
    it('loads comments for a post and renders them', async () => {
      await setup({ postId: 'p1' });

      expect(commentService.getComments).toHaveBeenCalledWith({ postId: 'p1', videoId: undefined });
      expect(el().querySelector('h3')?.textContent).toContain('Comments (1)');
      expect(el().querySelector('.comment-card .text')?.textContent).toContain('First!');
    });

    it('loads comments for a video', async () => {
      await setup({ videoId: 'v1' });
      expect(commentService.getComments).toHaveBeenCalledWith({ postId: undefined, videoId: 'v1' });
    });

    it('renders nested replies', async () => {
      commentService.getComments.mockReturnValue(
        of([comment({ replies: [comment({ id: 'r1', text: 'A reply', parentCommentId: 'c1' })] })]),
      );
      await setup({ postId: 'p1' });
      expect(el().querySelector('.reply-card .text')?.textContent).toContain('A reply');
    });

    it('shows the empty state and logs on load failure', async () => {
      vi.spyOn(console, 'error').mockImplementation(() => {});
      commentService.getComments.mockReturnValue(throwError(() => new Error('500')));
      await setup({ postId: 'p1' });

      expect(component.comments()).toEqual([]);
      expect(el().querySelector('.no-comments')).not.toBeNull();
      expect(console.error).toHaveBeenCalled();
    });

    it('shows a login prompt instead of the form for anonymous users', async () => {
      loggedIn.set(false);
      await setup({ postId: 'p1' });

      expect(el().querySelector('form.main-form')).toBeNull();
      expect(el().querySelector('.login-prompt a')?.getAttribute('href')).toBe('/login');
      expect(el().querySelector('.btn-reply')).toBeNull();
    });
  });

  describe('adding a comment', () => {
    beforeEach(() => setup({ postId: 'p1' }));

    it('creates the comment and prepends it', () => {
      const created = comment({ id: 'c2', text: 'New one' });
      commentService.createComment.mockReturnValue(of(created));
      component.newCommentText = 'New one';

      component.onAddComment();

      expect(commentService.createComment).toHaveBeenCalledWith({
        text: 'New one',
        postId: 'p1',
        videoId: undefined,
      });
      expect(component.comments().map((c) => c.id)).toEqual(['c2', 'c1']);
      expect(component.newCommentText).toBe('');
    });

    it('ignores blank text', () => {
      component.newCommentText = '   ';
      component.onAddComment();
      expect(commentService.createComment).not.toHaveBeenCalled();
    });

    it('keeps the text when the request fails (error is unhandled by the component)', async () => {
      const onUnhandledError = vi.fn();
      const previous = rxjsConfig.onUnhandledError;
      rxjsConfig.onUnhandledError = onUnhandledError;
      commentService.createComment.mockReturnValue(throwError(() => new Error('500')));
      component.newCommentText = 'Keep me';

      try {
        component.onAddComment();
        // RxJS reports unhandled errors on a macrotask.
        await new Promise((resolve) => setTimeout(resolve));
      } finally {
        rxjsConfig.onUnhandledError = previous;
      }

      // No `error` callback in onAddComment/onAddReply: the user gets no feedback.
      expect(onUnhandledError).toHaveBeenCalled();
      expect(component.newCommentText).toBe('Keep me');
      expect(component.comments().length).toBe(1);
    });
  });

  describe('replying', () => {
    beforeEach(() => setup({ videoId: 'v1' }));

    it('toggles the reply form from the Reply button', async () => {
      (el().querySelector('.btn-reply') as HTMLButtonElement).click();
      await fixture.whenStable();

      expect(component.replyToCommentId()).toBe('c1');
      expect(el().querySelector('.reply-form')).not.toBeNull();
      expect(el().querySelector('.btn-reply')?.textContent).toContain('Cancel');

      (el().querySelector('.btn-reply') as HTMLButtonElement).click();
      await fixture.whenStable();
      expect(component.replyToCommentId()).toBeNull();
    });

    it('creates a reply, appends it to the parent and closes the form', () => {
      const parent = component.comments()[0];
      const reply = comment({ id: 'r1', text: 'Agreed', parentCommentId: 'c1' });
      commentService.createComment.mockReturnValue(of(reply));
      component.replyToCommentId.set('c1');
      component.replyText = 'Agreed';

      component.onAddReply(parent);

      expect(commentService.createComment).toHaveBeenCalledWith({
        text: 'Agreed',
        postId: undefined,
        videoId: 'v1',
        parentCommentId: 'c1',
      });
      expect(component.comments()[0].replies).toEqual([reply]);
      expect(component.replyToCommentId()).toBeNull();
      expect(component.replyText).toBe('');
    });

    it('ignores a blank reply', () => {
      component.replyText = '';
      component.onAddReply(component.comments()[0]);
      expect(commentService.createComment).not.toHaveBeenCalled();
    });
  });
});
