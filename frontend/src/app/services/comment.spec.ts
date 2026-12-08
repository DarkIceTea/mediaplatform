import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CommentService } from './comment.service';

const API = 'http://localhost:5000/api/comments';

describe('CommentService', () => {
  let service: CommentService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(CommentService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('getCommentsByPostId() GETs comments filtered by post', () => {
    service.getCommentsByPostId('p1').subscribe();
    expect(http.expectOne(`${API}?postId=p1`).request.method).toBe('GET');
  });

  it('getComments() filters by postId when given', () => {
    service.getComments({ postId: 'p1', videoId: 'v1' }).subscribe();
    http.expectOne(`${API}?postId=p1`).flush([]);
  });

  it('getComments() filters by videoId when no postId is given', () => {
    let result: unknown;
    service.getComments({ videoId: 'v1' }).subscribe((r) => (result = r));
    http.expectOne(`${API}?videoId=v1`).flush([]);
    expect(result).toEqual([]);
  });

  it('getComments() sends no filter instead of "undefined" when neither id is given', () => {
    service.getComments({}).subscribe();
    const req = http.expectOne((r) => r.url === API);
    expect(req.request.urlWithParams).toBe(API);
    req.flush([]);
  });

  it('createComment() POSTs the request', () => {
    const body = { text: 'Nice', postId: 'p1', parentCommentId: 'c1' };
    service.createComment(body).subscribe();

    const req = http.expectOne(API);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(body);
  });
});
