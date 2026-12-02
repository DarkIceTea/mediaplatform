# Backend notes (backend/MediaPlatform)

## EF Core migrations — `--migrate` CLI
Every API `Program.cs` checks `args.Contains("--migrate")` right after `builder.Build()`: it resolves its DbContext, runs `MigrateAsync()` and exits without starting the web host. The k8s Jobs in `k8s/jobs/` use this. Startup auto-migration runs only when `IsDevelopment()`.
```bash
dotnet run --project MediaPlatform.Media.Api -- --migrate          # same flag on Identity/Content/Chat
dotnet ef migrations add <Name> --project MediaPlatform.Content.Api
```
Keep this pattern for any new service.

## Tests (`tests/`)
- One xUnit project per service (`MediaPlatform.<Service>.Api.Tests`) + `MediaPlatform.Tests.Common` (`TestJwt`, `ApiFactory<TProgram>`, `PostgresFixture`/`RedisFixture`).
- xUnit v3+ runs on Microsoft.Testing.Platform: `global.json` here opts `dotnet test` in (.NET 10 SDK refuses the VSTest path). Don't add `Microsoft.NET.Test.Sdk` / `xunit.runner.visualstudio`.
- Integration tests host the real `Program` via `WebApplicationFactory` in Development, so the service's startup migration builds the schema. Postgres/Redis come from Testcontainers (Docker required); each test class gets its own database. Settings go through `UseSetting` because `Program.cs` reads them before `Build()`.
- Identity/Content/Chat: full HTTP (+ SignalR long polling for `ChatHub`) with a real JWT cookie. Chat's Identity.Api call is replaced by a fake handler on the `identity-service` HttpClient.
- Media.Api is not hosted (its `Program.cs` downloads FFmpeg on Windows): `VideosController` is tested directly on SQLite in-memory, `ProcessVideoConsumer` on MassTransit's in-memory test harness with the same retry shape. The FFmpeg happy path is not covered.
- Content tests disable parallelization: feed cache keys in the shared Redis are global.
- Keep ASP.NET/EF test packages on `10.*` (11.x targets net11). The common project pins `Microsoft.EntityFrameworkCore.Relational` `10.*`, because services reference EF via `EF.Design` (`PrivateAssets=all`), which doesn't flow to test projects. No FluentAssertions (v8 is commercial): plain `Assert` + `FluentValidation.TestHelper`.

## Request validation (FluentValidation, no MediatR)
- `ServiceDefaults/Validation`: `builder.Services.AddRequestValidation(typeof(Program).Assembly)` registers the assembly's validators and a global `ValidationFilter` that runs `IValidator<T>` for every action argument and returns 400 `ValidationProblemDetails` with camelCase keys. It also turns off MVC's implicit `[Required]` for non-nullable references (validators own "required") and sets `CascadeMode.Stop` per rule.
- Validators live in `<Service>/Validation/`. Bind query strings to a DTO (`[FromQuery] GetPostsQuery`) and uploads to a `[FromForm]` record so the filter sees them; bare primitives and a bare `IFormFile` are not validated.
- Keep validators pure (no DB calls); existence/ownership checks stay in the controller.
- MVC filters don't run for SignalR: `ChatHub` calls its validator directly and throws `HubException`.
- Don't add MediatR: v13+ needs a commercial license, like MassTransit 9.

## Media.Api
- **MinIO** (`Services/MinioStorageService.cs`, AWS S3 SDK, `ForcePathStyle`, bucket `media-platform`): `Minio:Endpoint` is the address the service uses to talk to MinIO (in k8s: `http://minio:9000`); `Minio:PublicEndpoint` is the address used to build URLs the browser loads (in k8s: `http://localhost:9000`). Both default to `http://localhost:9000`. Never put the internal endpoint in URLs returned to clients.
- **FFmpeg** (`Program.cs`): on Windows, `Xabe.FFmpeg.Downloader` downloads binaries into `<BaseDirectory>/ffmpeg` on first run; elsewhere it uses `/usr/bin`, so Linux images must install `ffmpeg` there.
- **500 MB uploads** need the limit raised at every hop: Gateway Kestrel `MaxRequestBodySize`, Media.Api Kestrel `MaxRequestBodySize` + `FormOptions.MultipartBodyLengthLimit`, and `[RequestSizeLimit]` on `VideosController` upload. Change all of them together.
- **MinIO buckets**: `media-platform` is public-read (final videos, thumbnails, images); `media-uploads` is **private** staging for raw video uploads. Never put raw uploads in the public bucket.
- **MassTransit 8.\*** with two transports, chosen by the `messaging` connection string (RabbitMQ by default/locally; Azure Service Bus **Basic tier** when it contains `servicebus.windows.net`). Both use the same setup:
  - The consumer endpoint is registered once with the explicit name `MessagingQueues.VideoProcessing` (`video-processing`) and `ConfigureConsumeTopology = false`; both transports call `ConfigureEndpoints(context)`. Basic tier has queues only, no topics, so the controller must **send** to `queue:video-processing` via `ISendEndpointProvider`. Don't switch to `Publish` (publishing needs topics).
  - Azure Service Bus: the message lock is held for the whole processing time, including in-memory retries, so `MaxAutoRenewDuration` is raised to 30 min via `AddConfigureEndpointsCallback`. RabbitMQ's equivalent limit (`consumer_timeout`, 30 min by default) is a server setting.
  - Retry is set on the consumer (`ProcessVideoConsumer.RetryLimit` × `RetryInterval`, currently 3 × 5s). The consumer reads `context.GetRetryAttempt()` to know when it is on the last attempt, so keep the two in sync through those constants.
- **Video pipeline** (designed so any replica can process any upload):
  1. `VideosController.UploadVideo` streams the file to `media-uploads/{videoId}{ext}`, then saves the `Video` row (Processing), then sends `VideoUploadedEvent(VideoId, StorageKey, OriginalFileName, ContentType)`. Never put local file paths in messages.
  2. `ProcessVideoConsumer` skips videos that are no longer Processing (idempotent), downloads the raw file into a per-attempt temp dir, extracts duration and a thumbnail (Xabe.FFmpeg), uploads both to the public bucket, sets Ready, and deletes the raw object.
  3. On failure it rethrows (retry) until the last attempt, then sets Failed, deletes the raw object and does **not** rethrow. A shutdown cancellation is rethrown untouched, so the message is redelivered.
  - Known gap: the DB save and the message send in the controller are not atomic (a crash in between leaves a video stuck in Processing). The fix would be the MassTransit EF Core transactional outbox.

## Gateway rate limiting
Policies are defined in `MediaPlatform.Gateway/Program.cs` and assigned per route via `RateLimiterPolicy` in `appsettings.json`, partitioned by client IP and returning 429 with a JSON body:
- `auth-policy`: sliding window, 10 req/min (auth routes)
- `upload-policy`: fixed window, 3 req/min (uploads)
- `general-policy`: token bucket (everything else)

Rejections are logged as warnings (category `Gateway.RateLimiting`). Outside Development the gateway runs `UseForwardedHeaders` (`X-Forwarded-For`, `ForwardLimit = 1`, any proxy trusted) so partitions use the real client IP behind nginx-ingress, not the ingress pod IP. It is off in Development because there the gateway is exposed directly and the header would be client-controlled.

## Content.Api — Redis cache-aside
`builder.AddRedisDistributedCache("redis")` + `Common/DistributedCacheExtensions.cs` (`GetRecordAsync` / `SetRecordAsync`, default 5 min absolute TTL). Reads check the cache, then fall back to the DB and populate the cache; writes invalidate keys. Feed keys look like `posts_feed_p{page}_s{size}` and single posts `post_{id}`. The feed is cached for 2 min. `CreatePost` only removes `posts_feed_p1_s10`, so other pages stay stale for up to 2 min.

## Chat.Api — SignalR with Redis backplane
`AddSignalR().AddStackExchangeRedis(...)` lets hub messages reach users connected to any replica. Hub `/hubs/chat`: `SendMessage(receiverId, content)` → `ReceiveMessage` (receiver) / `MessageSent` (sender). The user list comes from Identity.Api over HTTP (`http://identity-api`).
