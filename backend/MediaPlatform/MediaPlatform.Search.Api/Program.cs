using System.Text;
using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Search.Api.Consumers;
using MediaPlatform.Search.Api.Indexing;
using MediaPlatform.Search.Api.Search;
using MediaPlatform.ServiceDefaults.Validation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddElasticsearchClient("elasticsearch");

builder.Services.AddSingleton<IndexInitializer>();
builder.Services.AddSingleton<SearchDocumentWriter>();
builder.Services.AddSingleton<SearchService>();

builder.Services.AddMassTransit(x =>
{
    // One queue for every indexing message, same transport rules as Media.Api:
    // sources Send to queue:search-indexing and consume topology is off
    // (Azure Service Bus Basic has no topics). Consumers that share an endpoint
    // name are hosted on that single queue.
    x.AddConsumer<PostIndexedConsumer>(ConfigureIndexingConsumer).Endpoint(ConfigureIndexingEndpoint);
    x.AddConsumer<VideoIndexedConsumer>(ConfigureIndexingConsumer).Endpoint(ConfigureIndexingEndpoint);
    x.AddConsumer<UserIndexedConsumer>(ConfigureIndexingConsumer).Endpoint(ConfigureIndexingEndpoint);

    var connectionString = builder.Configuration.GetConnectionString("messaging");

    if (connectionString != null && connectionString.Contains("servicebus.windows.net"))
    {
        x.UsingAzureServiceBus((context, cfg) =>
        {
            cfg.Host(connectionString);
            cfg.ConfigureEndpoints(context);
        });
    }
    else
    {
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

// Same idea as --migrate in the other services: the k8s Job runs this, then exits.
if (args.Contains("--init-indices"))
{
    Console.WriteLine("⏳ Creating search indices...");
    await app.Services.GetRequiredService<IndexInitializer>().EnsureIndicesAsync();
    Console.WriteLine("✅ Search indices are ready!");
    return;
}

if (app.Environment.IsDevelopment())
{
    await app.Services.GetRequiredService<IndexInitializer>().EnsureIndicesAsync();
}

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

static void ConfigureIndexingEndpoint(IEndpointRegistrationConfigurator e)
{
    e.Name = SearchQueues.Indexing;
    e.ConfigureConsumeTopology = false;
}

// Elasticsearch may be briefly unavailable (restart, GC pause): back off before the message
// goes to search-indexing_error. Stale versions are not errors (see SearchDocumentWriter).
static void ConfigureIndexingConsumer<TConsumer>(IConsumerConfigurator<TConsumer> c) where TConsumer : class =>
    c.UseMessageRetry(r => r.Intervals(
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)));
