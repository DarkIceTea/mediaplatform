import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { SearchResults } from './search-results';

const emptyCounts = { post: 0, video: 0, user: 0 };

describe('SearchResults', () => {
  let fixture: ComponentFixture<SearchResults>;
  let http: HttpTestingController;

  async function create(url: string) {
    await TestBed.configureTestingModule({
      imports: [SearchResults],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'search', component: SearchResults }])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    await TestBed.inject(Router).navigateByUrl(url);
    fixture = TestBed.createComponent(SearchResults);
    fixture.detectChanges();
  }

  afterEach(() => http.verify());

  it('searches with the query params from the URL', async () => {
    await create('/search?q=kubernetes&type=posts&page=2');

    const req = http.expectOne(r => r.url.endsWith('/api/search'));
    expect(req.request.params.get('q')).toBe('kubernetes');
    expect(req.request.params.get('type')).toBe('posts');
    expect(req.request.params.get('page')).toBe('2');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 10, countsByType: emptyCounts });
  });

  it('does not call the API for a too short query', async () => {
    await create('/search?q=a');
    http.expectNone(r => r.url.endsWith('/api/search'));
    expect(fixture.nativeElement.textContent).toContain('Type at least 2 characters');
  });

  it('renders highlighted titles and tab counters', async () => {
    await create('/search?q=video');

    http.expectOne(r => r.url.endsWith('/api/search')).flush({
      items: [{
        type: 'post', id: '1', score: 1,
        document: { type: 'post', id: '1', title: 'My video', content: 'text', createdAt: '2026-11-30T00:00:00Z', authorDisplayName: 'Ann', likesCount: 3 },
        highlights: { title: ['My <em>video</em>'] },
      }],
      totalCount: 1, page: 1, pageSize: 10, countsByType: { post: 1, video: 4, user: 0 },
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.hit h2 em')?.textContent).toBe('video');
    expect(Array.from(el.querySelectorAll('.tabs .count')).map(c => c.textContent)).toEqual(['5', '1', '4', '0']);
  });
});
