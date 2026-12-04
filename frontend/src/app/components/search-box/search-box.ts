import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { SearchService } from '../../services/search.service';
import { SEARCH_MAX_LENGTH, SEARCH_MIN_LENGTH, SearchSuggestion } from '../../models/search.models';

@Component({
  selector: 'app-search-box',
  standalone: true,
  templateUrl: './search-box.html',
  styleUrl: './search-box.scss'
})
export class SearchBox {
  private searchService = inject(SearchService);
  private router = inject(Router);

  readonly maxLength = SEARCH_MAX_LENGTH;
  query = signal('');
  suggestions = signal<SearchSuggestion[]>([]);
  open = signal(false);

  private input$ = new Subject<string>();

  constructor() {
    // Debounce + switchMap: one request per pause in typing, and a slow older
    // response can never overwrite a newer one. The gateway rate-limits this route.
    this.input$.pipe(
      map(q => q.trim()),
      debounceTime(300),
      distinctUntilChanged(),
      switchMap(q => q.length < SEARCH_MIN_LENGTH
        ? of([])
        : this.searchService.suggest(q).pipe(catchError(() => of([])))),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(list => this.suggestions.set(list));
  }

  onInput(value: string) {
    this.query.set(value);
    this.open.set(true);
    this.input$.next(value);
  }

  submit() {
    const q = this.query().trim();
    if (q.length < SEARCH_MIN_LENGTH) return;
    this.close();
    this.router.navigate(['/search'], { queryParams: { q } });
  }

  pick(suggestion: SearchSuggestion) {
    this.close();
    if (suggestion.type === 'post') this.router.navigate(['/posts', suggestion.id]);
    else if (suggestion.type === 'video') this.router.navigate(['/videos', suggestion.id]);
    else this.router.navigate(['/search'], { queryParams: { q: suggestion.text, type: 'users' } });
  }

  // Delay so a click on a suggestion lands before the list disappears.
  onBlur() {
    setTimeout(() => this.close(), 150);
  }

  icon(type: SearchSuggestion['type']) {
    return type === 'post' ? '📝' : type === 'video' ? '🎬' : '👤';
  }

  private close() {
    this.open.set(false);
  }
}
