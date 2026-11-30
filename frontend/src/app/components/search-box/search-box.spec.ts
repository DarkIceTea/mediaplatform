import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { SearchBox } from './search-box';

describe('SearchBox', () => {
  let component: SearchBox;
  let fixture: ComponentFixture<SearchBox>;
  let router: Router;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SearchBox],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(SearchBox);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);
    await fixture.whenStable();
  });

  it('navigates to /search with the trimmed query', () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.onInput('  kubernetes  ');
    component.submit();
    expect(navigate).toHaveBeenCalledWith(['/search'], { queryParams: { q: 'kubernetes' } });
  });

  it('does not search for a single character', () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.onInput('a');
    component.submit();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('opens a post suggestion directly', () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.pick({ type: 'post', id: '42', text: 'Hello' });
    expect(navigate).toHaveBeenCalledWith(['/posts', '42']);
  });
});
