import { TestBed } from '@angular/core/testing';
import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { VideoService } from './video.service';

const API = 'http://localhost:5000/api/videos';

describe('VideoService', () => {
  let service: VideoService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(VideoService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('getVideos() uses default paging', () => {
    service.getVideos().subscribe();
    expect(http.expectOne(`${API}?page=1&pageSize=12`).request.method).toBe('GET');
  });

  it('getVideos() passes custom paging', () => {
    service.getVideos(2, 6).subscribe();
    http.expectOne(`${API}?page=2&pageSize=6`).flush({});
  });

  it('getVideoById() GETs a single video', () => {
    service.getVideoById('v1').subscribe();
    expect(http.expectOne(`${API}/v1`).request.method).toBe('GET');
  });

  it('uploadVideo() POSTs FormData with progress reporting and emits progress events', () => {
    const formData = new FormData();
    formData.append('title', 'My video');
    const types: HttpEventType[] = [];
    service.uploadVideo(formData).subscribe((e) => types.push(e.type));

    const req = http.expectOne(`${API}/upload`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toBe(formData);
    expect(req.request.reportProgress).toBe(true);

    req.event({ type: HttpEventType.UploadProgress, loaded: 50, total: 100 });
    req.flush({ id: 'v1' });

    expect(types).toContain(HttpEventType.UploadProgress);
    expect(types).toContain(HttpEventType.Response);
  });

  it('toggleLike() POSTs an empty body', () => {
    let result: unknown;
    service.toggleLike('v1').subscribe((r) => (result = r));

    const req = http.expectOne(`${API}/v1/like`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({});
    req.flush({ isLiked: false, likesCount: 0 });
    expect(result).toEqual({ isLiked: false, likesCount: 0 });
  });
});
