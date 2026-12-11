// src/app/services/comment.service.ts
import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { CommentItem, CreateCommentRequest } from '../models/comment.models';

@Injectable({
  providedIn: 'root'
})
export class CommentService {
  private http = inject(HttpClient);
  private apiUrl = 'http://localhost:5000/api/comments'; 

  getCommentsByPostId(postId: string) {
    return this.http.get<CommentItem[]>(`${this.apiUrl}?postId=${postId}`);
  }

  // Filters by postId if given, otherwise by videoId; never sends a literal "undefined".
  getComments(target: { postId?: string; videoId?: string }) {
    let params = new HttpParams();
    if (target.postId) params = params.set('postId', target.postId);
    else if (target.videoId) params = params.set('videoId', target.videoId);
    return this.http.get<CommentItem[]>(this.apiUrl, { params });
  }

  createComment(request: CreateCommentRequest) {
    return this.http.post<CommentItem>(this.apiUrl, request);
  }
}