import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SearchService } from './search.service';

describe('SearchService', () => {
  let service: SearchService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(SearchService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends defaults for type, sort and paging', () => {
    service.search({ q: 'видео' }).subscribe();

    const req = http.expectOne(r => r.url === 'http://localhost:5000/api/search');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('q')).toBe('видео');
    expect(req.request.params.get('type')).toBe('all');
    expect(req.request.params.get('sort')).toBe('relevance');
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('pageSize')).toBe('10');
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 10, countsByType: { post: 0, video: 0, user: 0 } });
  });

  it('passes the selected tab and page', () => {
    service.search({ q: 'k8s', type: 'videos', sort: 'newest', page: 3, pageSize: 20 }).subscribe();

    const req = http.expectOne(r => r.url === 'http://localhost:5000/api/search');
    expect(req.request.params.get('type')).toBe('videos');
    expect(req.request.params.get('sort')).toBe('newest');
    expect(req.request.params.get('page')).toBe('3');
    expect(req.request.params.get('pageSize')).toBe('20');
    req.flush({ items: [], totalCount: 0, page: 3, pageSize: 20, countsByType: { post: 0, video: 0, user: 0 } });
  });

  it('requests suggestions', () => {
    let result: unknown;
    service.suggest('kub').subscribe(r => (result = r));

    const req = http.expectOne(r => r.url === 'http://localhost:5000/api/search/suggest');
    expect(req.request.params.get('q')).toBe('kub');
    req.flush([{ type: 'post', id: '1', text: 'Kubernetes' }]);
    expect(result).toEqual([{ type: 'post', id: '1', text: 'Kubernetes' }]);
  });
});
