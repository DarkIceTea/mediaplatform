import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { SearchParams, SearchResults, SearchSuggestion } from '../models/search.models';

@Injectable({
  providedIn: 'root'
})
export class SearchService {
  private http = inject(HttpClient);
  private apiUrl = 'http://localhost:5000/api/search';

  search({ q, type = 'all', sort = 'relevance', page = 1, pageSize = 10 }: SearchParams) {
    const params = new HttpParams()
      .set('q', q)
      .set('type', type)
      .set('sort', sort)
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<SearchResults>(this.apiUrl, { params });
  }

  suggest(q: string) {
    return this.http.get<SearchSuggestion[]>(`${this.apiUrl}/suggest`, { params: { q } });
  }
}
