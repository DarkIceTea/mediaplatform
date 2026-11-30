export type SearchDocumentType = 'post' | 'video' | 'user';
export type SearchTab = 'all' | 'posts' | 'videos' | 'users';
export type SearchSort = 'relevance' | 'newest';

export interface PostSearchDocument {
  type: 'post';
  id: string;
  title: string;
  content: string;
  coverImageUrl?: string;
  createdAt: string;
  authorDisplayName: string;
  likesCount: number;
}

export interface VideoSearchDocument {
  type: 'video';
  id: string;
  title: string;
  description?: string;
  thumbnailUrl?: string;
  durationSeconds: number;
  viewsCount: number;
  likesCount: number;
  createdAt: string;
  authorDisplayName: string;
}

export interface UserSearchDocument {
  type: 'user';
  id: string;
  userName: string;
  displayName: string;
  avatarUrl?: string;
  bio?: string;
  createdAt: string;
}

export type SearchDocument = PostSearchDocument | VideoSearchDocument | UserSearchDocument;

export interface SearchHit {
  type: SearchDocumentType;
  id: string;
  score: number | null;
  document: SearchDocument;
  /** Field → HTML-escaped fragments with matches wrapped in <em> (escaped by Elasticsearch). */
  highlights: Record<string, string[]>;
}

export interface SearchResults {
  items: SearchHit[];
  totalCount: number;
  page: number;
  pageSize: number;
  /** Matches per type for the whole query, regardless of the selected tab. */
  countsByType: Record<SearchDocumentType, number>;
}

export interface SearchSuggestion {
  type: SearchDocumentType;
  id: string;
  text: string;
}

export interface SearchParams {
  q: string;
  type?: SearchTab;
  sort?: SearchSort;
  page?: number;
  pageSize?: number;
}

/** Same limits as SearchQueryValidator on the backend. */
export const SEARCH_MIN_LENGTH = 2;
export const SEARCH_MAX_LENGTH = 100;
