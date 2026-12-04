using System.Text;
using MassTransit;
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
    x.AddSearchIndexingConsumers();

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
