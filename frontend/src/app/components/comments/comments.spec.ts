import { ComponentFixture, TestBed } from '@angular/core/testing';
import { computed, signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { config as rxjsConfig, of, Subject, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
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
  const submitButton = () => el().querySelector('form.main-form button') as HTMLButtonElement;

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

    it('shows the error asynchronously, keeps the text and re-enables the form', async () => {
      const onUnhandledError = vi.fn();
      const previous = rxjsConfig.onUnhandledError;
      rxjsConfig.onUnhandledError = onUnhandledError;
      const response = new Subject<CommentItem>();
      commentService.createComment.mockReturnValue(response);
      component.newCommentText = 'Keep me';

      try {
        el().querySelector('form.main-form')!.dispatchEvent(new Event('submit'));
        await fixture.whenStable();
        expect(submitButton().disabled).toBe(true);
        expect(submitButton().textContent).toContain('Sending...');

        // The real case: the HTTP error arrives after the submit event.
        response.error(new HttpErrorResponse({ status: 400, error: { errors: { Text: ['Text is too long.'] } } }));
        await fixture.whenStable();
        await new Promise((resolve) => setTimeout(resolve));
      } finally {
        rxjsConfig.onUnhandledError = previous;
      }

      expect(onUnhandledError).not.toHaveBeenCalled();
      expect(el().querySelector('.main-form .error')?.textContent).toContain('Text is too long.');
      expect(component.newCommentText).toBe('Keep me');
      expect(component.comments().length).toBe(1);
      expect(submitButton().disabled).toBe(false);
    });

    it('falls back to a generic message, and asks to log in again on 401', () => {
      commentService.createComment.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
      component.newCommentText = 'Hi';
      component.onAddComment();
      expect(component.commentError()).toBe('Failed to post the comment. Please try again.');

      commentService.createComment.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 401 })));
      component.onAddComment();
      expect(component.commentError()).toBe('Your session has expired. Please log in again.');
    });

    it('ignores a second submit while the first is in flight', () => {
      commentService.createComment.mockReturnValue(new Subject<CommentItem>());
      component.newCommentText = 'Once';

      component.onAddComment();
      component.onAddComment();

      expect(commentService.createComment).toHaveBeenCalledTimes(1);
    });

    it('clears the previous error on a successful retry', () => {
      component.commentError.set('Failed to post the comment. Please try again.');
      commentService.createComment.mockReturnValue(of(comment({ id: 'c2' })));
      component.newCommentText = 'Retry';

      component.onAddComment();

      expect(component.commentError()).toBe('');
      expect(component.isSubmittingComment()).toBe(false);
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

    it('keeps the reply form open with the text and shows the error on failure', async () => {
      const response = new Subject<CommentItem>();
      commentService.createComment.mockReturnValue(response);
      (el().querySelector('.btn-reply') as HTMLButtonElement).click();
      await fixture.whenStable();
      component.replyText = 'Agreed';

      (el().querySelector('.reply-form button') as HTMLButtonElement).click();
      await fixture.whenStable();
      expect((el().querySelector('.reply-form button') as HTMLButtonElement).disabled).toBe(true);

      response.error(new HttpErrorResponse({ status: 500 }));
      await fixture.whenStable();

      expect(component.replyToCommentId()).toBe('c1');
      expect(component.replyText).toBe('Agreed');
      expect(component.comments()[0].replies).toEqual([]);
      expect(el().querySelector('.reply-form .error')?.textContent).toContain(
        'Failed to post the reply. Please try again.',
      );
      expect((el().querySelector('.reply-form button') as HTMLButtonElement).disabled).toBe(false);
    });

    it('clears the reply error when the reply form is toggled', () => {
      component.replyError.set('Failed to post the reply. Please try again.');
      component.toggleReply('c1');
      expect(component.replyError()).toBe('');
    });
  });
});
