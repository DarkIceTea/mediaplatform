using System.Text;
using MassTransit;
using MediaPlatform.Media.Api.Consumers;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Messages;
using MediaPlatform.Media.Api.Services;
using MediaPlatform.ServiceDefaults.Validation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Xabe.FFmpeg;
using Xabe.FFmpeg.Downloader;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 500 * 1024 * 1024);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 500 * 1024 * 1024);

builder.AddNpgsqlDbContext<MediaDbContext>("mediadb");

if (OperatingSystem.IsWindows())
{
    var ffmpegPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg");
    if (!Directory.Exists(ffmpegPath) || !File.Exists(Path.Combine(ffmpegPath, "ffmpeg.exe")))
    {
        await FFmpegDownloader.GetLatestVersion(FFmpegVersion.Official, ffmpegPath);
    }
    FFmpeg.SetExecutablesPath(ffmpegPath);
}
else
{
    FFmpeg.SetExecutablesPath("/usr/bin");
}

builder.Services.AddScoped<IFileStorageService, MinioStorageService>();

builder.Services.AddMassTransit(x =>
{
    // Bus outbox: messages sent from controllers (scoped ISendEndpointProvider) are stored in the
    // OutboxMessage table by SaveChangesAsync and delivered by a background service, so the Video
    // row and its VideoUploadedEvent are saved atomically. Consumers are not affected: inside a
    // consumer, sends go through the ConsumeContext (see ProcessVideoConsumer for why).
    x.AddEntityFrameworkOutbox<MediaDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    // One explicit queue for both transports. The controller Sends to it directly, and
    // consume topology is off because Azure Service Bus Basic tier has no topics.
    // Retry lives on the consumer so it uses the same limit the consumer checks
    // to decide when to mark a video as Failed.
    x.AddConsumer<ProcessVideoConsumer>(c =>
            c.UseMessageRetry(r => r.Interval(ProcessVideoConsumer.RetryLimit, ProcessVideoConsumer.RetryInterval)))
        .Endpoint(e =>
        {
            e.Name = MessagingQueues.VideoProcessing;
            e.ConfigureConsumeTopology = false;
        });

    var connectionString = builder.Configuration.GetConnectionString("messaging");

    if (connectionString != null && connectionString.Contains("servicebus.windows.net"))
    {
        // Azure Service Bus (Basic tier: queues only)
        // The message lock is held for the whole processing time (including in-memory retries).
        // Processing a 500 MB video up to RetryLimit + 1 times can outlast the default auto-renew window;
        // if the lock is lost, completion fails and Service Bus redelivers the message.
        x.AddConfigureEndpointsCallback((_, _, endpoint) =>
        {
            if (endpoint is IServiceBusReceiveEndpointConfigurator sb)
                sb.MaxAutoRenewDuration = TimeSpan.FromMinutes(30);
        });

        x.UsingAzureServiceBus((context, cfg) =>
        {
            cfg.Host(connectionString);
            cfg.ConfigureEndpoints(context);
        });
    }
    else
    {
        // RabbitMQ (local / default)
        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(connectionString);
            cfg.ConfigureEndpoints(context);
        });
    }
});

var jwtSecret = builder.Configuration["JwtSettings:Secret"]!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
        ValidAudience = builder.Configuration["JwtSettings:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            if (ctx.Request.Cookies.TryGetValue("jwt", out var token)) ctx.Token = token;
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddRequestValidation(typeof(Program).Assembly);

var app = builder.Build();

if (args.Contains("--migrate"))
{
    Console.WriteLine("⏳ Start Migration mediadb...");
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
    await db.Database.MigrateAsync();
    Console.WriteLine("✅ Migrations mediadb successfully applied!");
    return;
}

if (args.Contains("--reindex"))
{
    Console.WriteLine("⏳ Sending all ready videos to the search index...");
    await SearchIndexing.ReindexAsync(app.Services);
    return;
}

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<MediaDbContext>().Database.Migrate();
}

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();