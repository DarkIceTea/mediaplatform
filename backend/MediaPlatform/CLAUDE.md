# Backend notes (backend/MediaPlatform)

## EF Core migrations — `--migrate` CLI
Every API `Program.cs` checks `args.Contains("--migrate")` right after `builder.Build()`: it resolves its DbContext, runs `MigrateAsync()` and exits without starting the web host. The k8s Jobs in `k8s/jobs/` use this. Startup auto-migration runs only when `IsDevelopment()`.
```bash
dotnet run --project MediaPlatform.Media.Api -- --migrate          # same flag on Identity/Content/Chat
dotnet ef migrations add <Name> --project MediaPlatform.Content.Api
```
Keep this pattern for any new service. Related one-shot flags: `--reindex` (Content/Media/Identity, see Search.Api below) and `--init-indices` (Search.Api).

For `dotnet ef migrations add`, Program.cs runs up to `Build()`, so set dummy env vars first: `ConnectionStrings__<db>`, `ConnectionStrings__messaging`, `JwtSettings__Secret` (no DB connection is made).

## Tests (`tests/`)
- One xUnit project per service (`MediaPlatform.<Service>.Api.Tests`) + `MediaPlatform.Tests.Common` (`TestJwt`, `ApiFactory<TProgram>`, `PostgresFixture`/`RedisFixture`).
- xUnit v3+ runs on Microsoft.Testing.Platform: `global.json` here opts `dotnet test` in (.NET 10 SDK refuses the VSTest path). Don't add `Microsoft.NET.Test.Sdk` / `xunit.runner.visualstudio`.
- Integration tests host the real `Program` via `WebApplicationFactory` in Development, so the service's startup migration builds the schema. Postgres/Redis come from Testcontainers (Docker required); each test class gets its own database. Settings go through `UseSetting` because `Program.cs` reads them before `Build()`.
- Identity/Content/Chat: full HTTP (+ SignalR long polling for `ChatHub`) with a real JWT cookie. Chat's Identity.Api call is replaced by a fake handler on the `identity-service` HttpClient.
- Hosted services with MassTransit (Identity/Content) have no broker in tests: their factory's `ConfigureTestServices` calls `AddMassTransitTestHarness` with the same `AddEntityFrameworkOutbox<TDbContext>` (in-memory transport, real outbox). Without it `Program.cs` fails on the missing `ConnectionStrings:messaging`. A stub consumer on `search-indexing` receives the messages: assert on `harness.Consumed` (the outbox forwards a serialized body, so `harness.Sent.Select<T>` never matches) and wait with `Eventually.TrueAsync`, not `Consumed.Any` (it returns early once the harness looks idle, before the polling outbox delivers).
- Search.Api: real Elasticsearch `8.19.4` from Testcontainers (`ElasticsearchFixture`, configured like k8s: security on, HTTP TLS off, no mmap). Startup in Development creates the indices. Aliases are global, so test classes share the indices: every test tags its documents with `TestData.NewToken()` and searches for that token, never asserting on index-wide counts. `factory.SeedAsync` writes through `SearchDocumentWriter` and refreshes; consumer tests send through the harness to the real consumers (`AddSearchIndexingConsumers()`, shared with `Program.cs`) and read back with GET (realtime, no refresh needed).
- Media.Api is not hosted (its `Program.cs` downloads FFmpeg on Windows): `VideosController` is tested directly on SQLite in-memory, `ProcessVideoConsumer` on MassTransit's in-memory test harness with the same retry shape, `--reindex` (`SearchIndexing.ReindexAsync`) on the harness too. The FFmpeg tests run real binaries found by `TestFfmpeg` (`FFMPEG_PATH`, `PATH`, or Media.Api's Windows download folder `MediaPlatform.Media.Api/bin/*/net10.0/ffmpeg`): skipped locally when missing, failed when `CI=true` (CI installs `ffmpeg` via apt). Controller tests check the outbox rule "Send before `SaveChangesAsync`" by counting rows inside the Send callback.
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
  1. `VideosController.UploadVideo` streams the file to `media-uploads/{videoId}{ext}`, then sends `VideoUploadedEvent(VideoId, StorageKey, OriginalFileName, ContentType)` and saves the `Video` row (Processing) in one `SaveChangesAsync` through the EF Core bus outbox (see "Transactional outbox"). Never put local file paths in messages.
  2. `ProcessVideoConsumer` skips videos that are no longer Processing (idempotent), downloads the raw file into a per-attempt temp dir, extracts duration and a thumbnail (Xabe.FFmpeg), uploads both to the public bucket, sets Ready, deletes the raw object, then sends `VideoIndexed` (outside the try, so a failed send never marks the video Failed). An already Ready video re-sends `VideoIndexed` on redelivery: that covers a crash between saving Ready and sending. There is deliberately no consumer outbox here: it would hold a DB transaction open for the whole download + FFmpeg run.
  3. On failure it rethrows (retry) until the last attempt, then sets Failed, deletes the raw object and does **not** rethrow. A shutdown cancellation is rethrown untouched, so the message is redelivered.

## Gateway rate limiting
Policies are defined in `MediaPlatform.Gateway/Program.cs` and assigned per route via `RateLimiterPolicy` in `appsettings.json`, partitioned by client IP and returning 429 with a JSON body:
- `auth-policy`: sliding window, 10 req/min (`/api/auth/*`: login, register). `/api/auth/users` is not proxied at all: the gateway maps it to 404.
- `upload-policy`: fixed window, 3 req/min (`/api/media/*` and `/api/videos/upload`, one shared counter per IP; the rest of `/api/videos` is on `general-policy`)
- `search-policy`: token bucket, 30 tokens, +5 per 5 s (`/api/search/*`; suggest is called while typing)
- `general-policy`: token bucket, 60 tokens, +10 per 10 s (everything else, including `/api/auth/me` and `/api/auth/logout`: the SPA calls `/me` on every page load, so they have their own, more specific routes and must not share the strict auth bucket)

Rejections are logged as warnings (category `Gateway.RateLimiting`). Outside Development the gateway runs `UseForwardedHeaders` (`X-Forwarded-For`, `ForwardLimit = 1`, any proxy trusted) so partitions use the real client IP behind nginx-ingress, not the ingress pod IP. It is off in Development because there the gateway is exposed directly and the header would be client-controlled.

## Content.Api — Redis cache-aside
`builder.AddRedisDistributedCache("redis")` + `Common/DistributedCacheExtensions.cs` (`GetRecordAsync` / `SetRecordAsync`, default 5 min absolute TTL). Reads check the cache, then fall back to the DB and populate the cache; writes invalidate keys. Feed keys look like `posts_feed_p{page}_s{size}` and single posts `post_{id}`. The feed is cached for 2 min. `GetPostById` caches `post_{id}` for 2 min with `IsLiked = false` (the part every user shares) and reads `IsLiked` with a separate primary-key query per request; never put per-user fields into a shared cache entry. `ToggleLike` removes `post_{id}`. `CreatePost` only removes `posts_feed_p1_s10`, so other pages stay stale for up to 2 min.

## Chat.Api — SignalR with Redis backplane
`AddSignalR().AddStackExchangeRedis(...)` lets hub messages reach users connected to any replica. Hub `/hubs/chat`: `SendMessage(receiverId, content)` → `ReceiveMessage` (receiver) / `MessageSent` (sender). The user list comes from Identity.Api over HTTP (`http://identity-api`).

## Transactional outbox (MassTransit 8 EF Core)
Content.Api, Media.Api and Identity.Api register `AddEntityFrameworkOutbox<TDbContext>(o => { o.UsePostgres(); o.UseBusOutbox(); })` and map `AddInboxStateEntity/AddOutboxMessageEntity/AddOutboxStateEntity` in their DbContext (migration `AddOutbox`).
- **Send before `SaveChangesAsync`.** With the bus outbox, a Send through the scoped `ISendEndpointProvider` (in a controller) only adds an `OutboxMessage` to the DbContext; `SaveChangesAsync` commits it with the data, and a background service delivers it. A Send after `SaveChangesAsync` is never stored.
- Inside a consumer, sends go through the `ConsumeContext` and are **not** outboxed (no consumer outbox is configured).
- **Identity.Api** can't open an explicit transaction: Aspire's `AddNpgsqlDbContext` enables a retrying execution strategy that rejects user-initiated transactions. `Register` sets `user.Id` up front, sends `UserIndexed`, then `UserManager.CreateAsync` saves the user and the message in its single `SaveChangesAsync`.
- `--reindex` (Content/Media/Identity) starts the bus and sends every row straight to `queue:search-indexing`, bypassing the outbox (read-only and idempotent, so just re-run it).

## Search.Api — Elasticsearch read model
- **Client**: `Aspire.Elastic.Clients.Elasticsearch` 13.3.0 → `Elastic.Clients.Elasticsearch` 8.19 (`AddElasticsearchClient("elasticsearch")`, adds a health check). AppHost uses `Aspire.Hosting.Elasticsearch` 13.3.0, the last published version (works with the 13.6 SDK).
- **Messages** (`MediaPlatform.Contracts/Search`, matched by full type name, keep the namespace): `PostIndexed`, `VideoIndexed` (Ready videos only), `UserIndexed` (public profile only). Each one carries the whole document (upsert), so Search.Api never calls other services.
- **Queue**: everything is *sent* to `search-indexing` (Azure Service Bus Basic has no topics, same rule as `video-processing`). The three consumers share that endpoint (`.Endpoint(e => e.Name = SearchQueues.Indexing)`, consume topology off), with retry 1/5/15/30 s.
- **Ordering**: `SearchDocumentWriter` indexes with `version = OccurredAt.Ticks`, `version_type = external`. Elasticsearch answers 409 to an older version; that is logged and skipped, so redelivered or late messages can't overwrite newer data.
- **Indices**: `Indexing/Mappings/*.json` (embedded resources, `"dynamic": "strict"`: an unknown field fails instead of being indexed). One physical index per type (`posts-v1`, ...) behind an alias (`posts`); code only uses aliases. Text fields are multi-fields: standard + `.ru` (russian) + `.en` (english); `title`/`displayName`/`userName` also have `.suggest` (`search_as_you_type`). Every document has a `type` keyword (`post`/`video`/`user`).
- **Changing a mapping**: bump `Version` in `SearchIndices`, deploy, run `--init-indices` (creates `-v2`), reindex into it, then move the alias. `IndexInitializer` only creates missing aliases; it never migrates.
- **Init**: `--init-indices` (k8s Job `search-index-init-job`) creates the indices and aliases if missing, idempotent and race-safe. In Development it also runs at startup.
- **Query** (`Search/SearchService.cs`): `multi_match` `most_fields` with `fuzziness: AUTO` over all three aliases. The tab filter is a `post_filter` on `type`, so the `by_type` terms aggregation (tab counters) always counts all matches. Highlight uses `encoder: html` (user text is escaped by Elasticsearch, so the frontend may bind it with `[innerHTML]`). Suggest is `bool_prefix` over the `.suggest` subfields. Validation: `q` 2–100 chars, `page` ≤ 100, `pageSize` ≤ 50 (`from + size` must stay under 10 000).
- **Not pushed on purpose**: video view counts (every `GetVideoById` would send a message); they catch up on the next like or `--reindex`. There are no delete/edit endpoints yet; adding one means sending an `...Indexed` (or a new `...Removed`) message.
- **k8s**: `k8s/elasticsearch` (single node, `node.store.allow_mmap=false` so no `vm.max_map_count` initContainer is needed; security on, HTTP TLS off, ClusterIP only) and `k8s/rabbitmq`. Secrets: `.elasticsearch.secrets` (`ELASTIC_PASSWORD`), `.rabbitmq.secrets`, `.search-api.secrets` (`ConnectionStrings__elasticsearch=http://elastic:<pw>@elasticsearch:9200`, `ConnectionStrings__messaging`). Content/Media/Identity secrets also need `ConnectionStrings__messaging`.
- **Local Docker Desktop/WSL2**: if the Elasticsearch container exits on start, run `wsl -d docker-desktop sysctl -w vm.max_map_count=262144`.
