import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DatePipe, DecimalPipe, SlicePipe } from '@angular/common';
import { catchError, map, of, switchMap } from 'rxjs';
import { SearchService } from '../../services/search.service';
import { ChatService } from '../../services/chat.service';
import { AuthService } from '../../services/auth.service';
import { getErrorMessage } from '../../utils/http-error';
import {
  SEARCH_MIN_LENGTH,
  SearchDocumentType,
  SearchHit,
  SearchParams,
  SearchResults as SearchResultsModel,
  SearchSort,
  SearchTab,
  UserSearchDocument,
} from '../../models/search.models';

const PAGE_SIZE = 10;

interface Tab {
  key: SearchTab;
  label: string;
  countKey?: SearchDocumentType;
}

@Component({
  selector: 'app-search-results',
  standalone: true,
  imports: [RouterLink, DatePipe, DecimalPipe, SlicePipe],
  templateUrl: './search-results.html',
  styleUrl: './search-results.scss'
})
export class SearchResults {
  private searchService = inject(SearchService);
  private chatService = inject(ChatService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  authService = inject(AuthService);

  readonly minLength = SEARCH_MIN_LENGTH;
  readonly tabs: Tab[] = [
    { key: 'all', label: 'All' },
    { key: 'posts', label: 'Posts', countKey: 'post' },
    { key: 'videos', label: 'Videos', countKey: 'video' },
    { key: 'users', label: 'People', countKey: 'user' },
  ];

  // The URL is the single source of truth: tabs, sort and paging only change query params,
  // so results are shareable and the back button works.
  private params$ = this.route.queryParamMap.pipe(
    map((p): Required<SearchParams> => ({
      q: (p.get('q') ?? '').trim(),
      type: (p.get('type') as SearchTab) || 'all',
      sort: (p.get('sort') as SearchSort) || 'relevance',
      page: Math.max(1, Number(p.get('page')) || 1),
      pageSize: PAGE_SIZE,
    })),
  );
  params = toSignal(this.params$, { requireSync: true });

  results = signal<SearchResultsModel | null>(null);
  isLoading = signal(false);
  error = signal<string | null>(null);

  totalPages = computed(() => Math.ceil((this.results()?.totalCount ?? 0) / PAGE_SIZE));

  constructor() {
    this.params$.pipe(
      switchMap(params => {
        this.error.set(null);
        if (params.q.length < SEARCH_MIN_LENGTH) return of(null);

        this.isLoading.set(true);
        return this.searchService.search(params).pipe(
          catchError(err => {
            this.error.set(getErrorMessage(err, 'Search is unavailable right now.'));
            return of(null);
          }),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe(res => {
      this.results.set(res);
      this.isLoading.set(false);
    });
  }

  count(tab: Tab) {
    const counts = this.results()?.countsByType;
    if (!counts) return 0;
    return tab.countKey ? counts[tab.countKey] : counts.post + counts.video + counts.user;
  }

  setParams(changes: Partial<SearchParams>) {
    // Changing the tab or the sort starts again from page 1.
    const page = changes.page ?? 1;
    this.router.navigate([], { queryParams: { ...changes, page }, queryParamsHandling: 'merge' });
  }

  /** Highlighted fragments, already HTML-escaped by Elasticsearch (encoder: html), or null. */
  highlight(hit: SearchHit, field: string): string | null {
    return hit.highlights[field]?.join(' … ') ?? null;
  }

  formatDuration(seconds: number) {
    const s = Math.round(seconds);
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  }

  message(user: UserSearchDocument) {
    this.chatService.activeUser.set({ id: user.id, userName: user.userName, displayName: user.displayName });
    this.router.navigate(['/chat']);
  }
}
