using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;


var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.Configure<KestrelServerOptions>(options =>
{
    options.Limits.MaxRequestBodySize = 500 * 1024 * 1024; 
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 500 * 1024 * 1024; 
});


builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
    {
        policy.WithOrigins("http://localhost:4200")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (context, token) =>
    {
        var http = context.HttpContext;
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("Gateway.RateLimiting");

        logger.LogWarning("Rate limit exceeded: {Method} {Path} from {ClientIp}",
            http.Request.Method, http.Request.Path, http.Connection.RemoteIpAddress);

        http.Response.ContentType = "application/json";
        await http.Response.WriteAsync(
            "{\"error\": \"Too many requests. Please wait a minute.\", \"status\": 429}",
            cancellationToken: token);
    };

    options.AddPolicy("auth-policy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetSlidingWindowLimiter(clientIp, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6, 
            QueueLimit = 0
        });
    });

    options.AddPolicy("upload-policy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 3,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    
    // Search hits Elasticsearch on every keystroke (suggest), so it gets its own bucket:
    // enough for typing with a 300 ms debounce, but it can't starve the general routes.
    options.AddPolicy("search-policy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetTokenBucketLimiter(clientIp, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 30,
            TokensPerPeriod = 5,
            ReplenishmentPeriod = TimeSpan.FromSeconds(5),
            QueueLimit = 0
        });
    });

    options.AddPolicy("general-policy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetTokenBucketLimiter(clientIp, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 60,
            TokensPerPeriod = 10,
            ReplenishmentPeriod = TimeSpan.FromSeconds(10),
            QueueLimit = 0
        });
    });
});

// In k8s the gateway is a ClusterIP behind nginx-ingress, whose pod IP is dynamic:
// trust any proxy but only the last hop (set by nginx), so clients can't spoof their IP
// by prepending X-Forwarded-For values. Rate-limit partitions depend on this.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

// Locally (Aspire) the gateway is exposed directly, so forwarded headers would be client-controlled.
if (!app.Environment.IsDevelopment())
{
    app.UseForwardedHeaders();
}

app.MapDefaultEndpoints();



app.UseCors("AllowAngular");

app.UseRateLimiter();

// Internal-only Identity.Api endpoint: it lists every user without authentication, because
// Chat.Api calls it server-to-server (http://identity-api, never through the gateway).
// Its literal route wins over YARP's /api/auth/{**catch-all}, so it is never proxied. Any method.
app.Map("/api/auth/users", () => Results.NotFound());

app.MapReverseProxy();

app.Run();