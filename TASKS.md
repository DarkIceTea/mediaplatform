# Tasks

Improvement backlog from the project review (2026-11-26), last checked against the code on 2026-12-11. Ordered by priority.

## 1. Bugs & risks

- [x] **Video pipeline: stop passing a local temp file path in the message** (done: raw uploads staged in private MinIO bucket `media-uploads`; also fixed RabbitMQ queue-name mismatch)
  - `VideosController.UploadVideo` saves the upload to a local temp file and sends its path in `VideoUploadedEvent`. This breaks with more than one replica, a separate worker, or a pod restart.
  - `ProcessVideoConsumer` deletes the temp file and saves `Failed` in `finally` on the first error, so the RabbitMQ retries (3 × 5s) can never succeed.
  - Fix: stream the upload to MinIO under a staging key (e.g. `raw/{videoId}`) and send that key in the message. The consumer downloads it, processes it, then deletes it. Only delete or mark `Failed` on the last retry (`context.GetRetryAttempt()`).
- [x] **Close the public `/api/auth/users` endpoint** (done: the gateway maps it to 404; Chat.Api still calls Identity.Api directly)
  - The gateway route `/api/auth/{**catch-all}` makes it public, so anyone can list all users.
  - Fix: block the path at the gateway, or protect it with an internal API key or a service-only auth policy (Chat.Api calls it server-to-server).
- [x] **Fix the view counter and like counting in `VideosController.GetVideoById`** (done: `ExecuteUpdateAsync` + COUNT/EXISTS projection)
  - The read-modify-write of `ViewsCount++` loses views when requests arrive at the same time. Use `ExecuteUpdateAsync(s => s.SetProperty(v => v.ViewsCount, v => v.ViewsCount + 1))`.
  - It loads every `Like` row just to count them. Use `CountAsync` / `AnyAsync` instead.
- [x] **Rate-limit video uploads with `upload-policy`** (done: `videos-upload-route`)
  - `/api/videos/upload` matches `videos-route` (`general-policy`). Add a more specific gateway route for it that uses `upload-policy`.
- [x] **Move `/api/auth/me` and `/api/auth/logout` out of `auth-policy`** (done: `auth-me-route` / `auth-logout-route` on `general-policy`; Postman `RL Me is not limited by auth-policy`)
  - Both match `auth-route` (`/api/auth/{**catch-all}`), whose `auth-policy` allows 10 req/min per IP. The frontend now calls `/me` on every page load (session restore), so about 10 reloads in a minute return 429: the user looks logged out, and login/register are blocked for the rest of the window.
  - Fix: add more specific gateway routes for `/api/auth/me` and `/api/auth/logout` to `identity-cluster` with `general-policy` (or a new, looser policy), and keep `auth-policy` only for `login`/`register`. Check with a Postman/curl loop that `/me` no longer returns 429 after 10 calls.
- [ ] **Smaller issues**
  - [ ] Every video is stored with content type `"video/mp4"`, whatever its real format. Check the format, or convert to MP4 with FFmpeg. (partly done: the client content type is now passed through, but not checked)
  - [x] The Azure Service Bus transport has no `UseMessageRetry`. Configure retry the same way on both transports. (done with the pipeline fix)
  - [ ] `ChatHub.SendMessage`: add a maximum message length and check that the receiver exists. (partly done: `SendMessageCommandValidator` limits content to 2000 chars and rejects messages to yourself; the receiver's existence is still not checked)

- [ ] **Video processing: move final failures to the error/dead-letter queue instead of handling them in the consumer**
  - Today: after the last retry, `ProcessVideoConsumer` sets `Failed`, deletes the raw upload and does not rethrow, so the message is acknowledged. Failures only show up in logs and as `Failed` rows, and can't be replayed.
  - In the final `catch`: set `Failed`, **keep** the raw file in `media-uploads`, and rethrow, so the message lands in `video-processing_error` (RabbitMQ) / the dead-letter queue (Azure Service Bus) with exception details in its headers.
  - Idempotency check: skip only `Ready` videos. On redelivery, move `Failed` back to `Processing` and process again, so moving messages from the DLQ back to the main queue reprocesses them.
  - Add a MinIO lifecycle rule on `media-uploads` (e.g. expire objects after 7 days) to remove raw files of failed videos and uploads orphaned between upload and send.
  - Add an alert when the error/dead-letter queue has more than 0 messages.

- [x] **Add the MassTransit EF Core transactional outbox to Media.Api** (done: `AddEntityFrameworkOutbox<MediaDbContext>`, also used by Content.Api and Identity.Api) so the video row save and the `VideoUploadedEvent` send in `UploadVideo` are atomic (today a crash between them leaves the video stuck in Processing).

## 2. Structure & maintainability

- [ ] Move the `AddJwtBearer` cookie setup, now copied in five services (Identity, Content, Media, Chat, Search), into `ServiceDefaults` as one extension method (e.g. `builder.AddCookieJwtAuth()`).
- [ ] Move the JWT secret in `AppHost.cs` into `builder.AddParameter("jwt-secret", secret: true)` + `dotnet user-secrets`.
- [ ] Read the MinIO credentials in `MinioStorageService` from configuration instead of hardcoding them.
- [ ] Check that the MinIO bucket exists once at startup (hosted service), not on every upload. (`EnsureBucketAsync` still runs a `DoesS3BucketExistV2Async` round trip per upload)
- [ ] Delete the leftover `MediaPlatform.Api`, `.Core`, `.Infrastructure` folders. Decide whether `*.DotSettings.user` and `aspirate-state.json` belong in git.

## 3. Testing

Per-service integration tests already exist (`tests/`, `WebApplicationFactory` + Testcontainers: register/login/`/me`, feed cache invalidation, the video pipeline on the MassTransit harness). Still missing: end-to-end tests through the gateway.

- [ ] Add end-to-end tests with `Aspire.Hosting.Testing` (they run the real AppHost: gateway, cookie auth, Postgres):
  - [ ] register → login → `/me`
  - [ ] create a post → it shows up in the feed (tests cache invalidation)
  - [ ] upload a video → its status becomes `Ready`
- [x] Run the tests in CI. (done: `build-backend` runs `dotnet test` with Testcontainers, `build-frontend` runs Vitest)

## 4. CI/CD

- [x] Rename `frontend/dockerfile` to `frontend/Dockerfile`. Linux runners are case-sensitive.
- [x] Tag images with the commit SHA as well as `:latest`, so deployments can be traced and rolled back. (CI already pushes `:<sha>`)
- [x] Add `dev` to the CI `push` / `pull_request` triggers. (images are built there but pushed only from `master`)

## 5. Caching

- [ ] Replace the single-key feed invalidation in `CreatePost` (only `posts_feed_p1_s10`) with a version key: build keys as `posts_feed_v{n}_p{page}_s{size}` and increment `n` on every write.

## 6. Small defects (from the 2026-12-02 test pass)

- [x] `PostsController.GetPostById` read `post_{id}` from the cache but never wrote it. (done 2026-12-11: the shared part is cached, `IsLiked` is read per user)
- [x] `ChatService.startConnection()` opened a second hub while `Connecting`. (done 2026-12-11)
- [ ] `PostCreate.errorMessage` and the `VideoUpload` error fields are plain fields, not signals. They only render because another signal changes in the same callback.
- [ ] Align Aspire versions: SDK/hosting are 13.6.5, but `Aspire.Hosting.RabbitMQ` 17.0.0 pulls `Aspire.Hosting` 17.0.0. Do it when moving to Aspire 17.

## 7. Features

- [ ] "Sign in with Google" as an external login in Identity.Api, issuing the same `jwt` cookie (planned 2026-12-04, not started; Keycloak deferred). Optional companion: RS256 + JWKS instead of the shared JWT secret.
