import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { CommentService } from '../../services/comment.service';
import { AuthService } from '../../services/auth.service';
import { CommentItem } from '../../models/comment.models';
import { getErrorMessage } from '../../utils/http-error';

@Component({
  selector: 'app-comments',
  standalone: true,
  imports: [FormsModule, DatePipe, RouterLink],
  templateUrl: './comments.html',
  styleUrl: './comments.scss'
})
export class Comments implements OnInit {
  postId = input<string | undefined>();
  videoId = input<string | undefined>();

  private commentService = inject(CommentService);
  authService = inject(AuthService);

  comments = signal<CommentItem[]>([]);
  newCommentText = '';
  isSubmittingComment = signal(false);
  commentError = signal('');

  replyToCommentId = signal<string | null>(null);
  replyText = '';
  isSubmittingReply = signal(false);
  replyError = signal('');

  ngOnInit() {
    this.loadComments();
  }

  loadComments() {
    this.commentService.getComments({ postId: this.postId(), videoId: this.videoId() }).subscribe({
      next: (data) => this.comments.set(data),
      error: (err) => console.error(err)
    });
  }

  toggleReply(commentId: string) {
    this.replyToCommentId.set(this.replyToCommentId() === commentId ? null : commentId);
    this.replyError.set('');
  }

  onAddComment() {
    if (!this.newCommentText.trim() || this.isSubmittingComment()) return;

    this.isSubmittingComment.set(true);
    this.commentError.set('');

    this.commentService.createComment({
      text: this.newCommentText,
      postId: this.postId(),
      videoId: this.videoId()
    }).subscribe({
      next: (created) => {
        this.comments.update(list => [created, ...list]);
        this.newCommentText = '';
        this.isSubmittingComment.set(false);
      },
      // Keep the typed text so the user can retry.
      error: (err) => {
        this.commentError.set(this.submitErrorMessage(err, 'Failed to post the comment. Please try again.'));
        this.isSubmittingComment.set(false);
      }
    });
  }

  onAddReply(parentComment: CommentItem) {
    if (!this.replyText.trim() || this.isSubmittingReply()) return;

    this.isSubmittingReply.set(true);
    this.replyError.set('');

    this.commentService.createComment({
      text: this.replyText,
      postId: this.postId(),
      videoId: this.videoId(),
      parentCommentId: parentComment.id
    }).subscribe({
      next: (created) => {
        this.comments.update(list =>
          list.map(c => {
            if (c.id === parentComment.id) {
              return { ...c, replies: [...c.replies, created] };
            }
            return c;
          })
        );
        this.replyToCommentId.set(null);
        this.replyText = '';
        this.isSubmittingReply.set(false);
      },
      // Keep the form open with the typed text so the user can retry.
      error: (err) => {
        this.replyError.set(this.submitErrorMessage(err, 'Failed to post the reply. Please try again.'));
        this.isSubmittingReply.set(false);
      }
    });
  }

  private submitErrorMessage(err: unknown, fallback: string): string {
    if (err instanceof HttpErrorResponse && err.status === 401) {
      return 'Your session has expired. Please log in again.';
    }
    return getErrorMessage(err, fallback);
  }
}
