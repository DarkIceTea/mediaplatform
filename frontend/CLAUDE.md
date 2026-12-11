# Frontend notes (frontend/)

Angular 22, standalone components only (no NgModules); each component has separate `.html/.scss/.spec.ts` files and uses `inject()`. Tests: Vitest (`npm test`; single file: `npx ng test --include <path>.spec.ts`). Formatting: Prettier.

## State: signals, not BehaviorSubject
Shared state lives in services as signals: `AuthService.currentUser`, `ChatService.messages` / `activeUser`. Components read them directly. Use `signal`/`computed` for new state instead of RxJS `BehaviorSubject`; keep RxJS for HTTP streams.

## Auth
- `interceptors/credentials.intersceptor.ts` (filename misspelled) is a functional `HttpInterceptorFn` that adds `withCredentials: true` so the HttpOnly `jwt` cookie is sent through the gateway (`http://localhost:5000`, hardcoded in services).
- Never read or store tokens in `localStorage`. JS can't touch the HttpOnly cookie: `logout()` POSTs `/api/auth/logout` (the server expires it), then clears `currentUser` even if that request fails.
- Session restore: `provideAppInitializer` in `app.config.ts` starts `AuthService.restoreSession()` (one shared `/me` call; 401 → `null`, never errors) without blocking bootstrap. `authGuard` waits for it when `isAuthenticated()` is false, then re-reads the signal, so a reload on a guarded route doesn't bounce to /login. `login()`/`register()` complete only after `/me` has loaded the user.
- `/me` and `/logout` have their own gateway routes on `general-policy`, so page reloads don't use up the strict `auth-policy` (10 req/min) that guards login/register.
- `app.config.ts` registers `provideHttpClient()` twice; the interceptor must be on the effective registration.

## Chat (SignalR)
`ChatService` builds the hub connection with `@microsoft/signalr`, `.withUrl(`${gatewayUrl}/hubs/chat`, { withCredentials: true })`. Without `withCredentials`, the cookie isn't sent and the hub returns 401.

## Optimistic UI for likes
`post-detail` and `video-watch` save `previousState`, update the signal immediately, then reconcile with the server's `{ isLiked, likesCount }`. On error they roll back with `set(previousState)`. Follow the same pattern for new toggle-style actions.
