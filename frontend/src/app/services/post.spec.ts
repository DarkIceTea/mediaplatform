import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PostService } from './post.service';

const API = 'http://localhost:5000/api';

describe('PostService', () => {
  let service: PostService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PostService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('getPosts() uses default paging', () => {
    const page = { items: [], totalCount: 0, page: 1, pageSize: 10 };
    let result: unknown;
    service.getPosts().subscribe((r) => (result = r));

    const req = http.expectOne(`${API}/posts?page=1&pageSize=10`);
    expect(req.request.method).toBe('GET');
    req.flush(page);
    expect(result).toEqual(page);
  });

  it('getPosts() passes custom paging', () => {
    service.getPosts(3, 25).subscribe();
    http.expectOne(`${API}/posts?page=3&pageSize=25`).flush({});
  });

  it('getPostById() GETs a single post', () => {
    service.getPostById('p1').subscribe();
    expect(http.expectOne(`${API}/posts/p1`).request.method).toBe('GET');
  });

  it('createPost() POSTs the request body', () => {
    const body = { title: 'T', content: 'C', coverImageUrl: 'http://img' };
    let id: string | undefined;
    service.createPost(body).subscribe((r) => (id = r.id));

    const req = http.expectOne(`${API}/posts`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(body);
    req.flush({ id: 'new-id' });
    expect(id).toBe('new-id');
  });

  it('uploadImage() POSTs a FormData with the file', () => {
    const file = new File(['img'], 'cover.png', { type: 'image/png' });
    service.uploadImage(file).subscribe();

    const req = http.expectOne(`${API}/media/upload-image`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toBeInstanceOf(FormData);
    expect((req.request.body as FormData).get('file')).toBeInstanceOf(File);
    expect(((req.request.body as FormData).get('file') as File).name).toBe('cover.png');
  });

  it('toggleLike() POSTs an empty body and returns the server state', () => {
    let result: unknown;
    service.toggleLike('p1').subscribe((r) => (result = r));

    const req = http.expectOne(`${API}/posts/p1/like`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({});
    req.flush({ isLiked: true, likesCount: 5 });
    expect(result).toEqual({ isLiked: true, likesCount: 5 });
  });
});
