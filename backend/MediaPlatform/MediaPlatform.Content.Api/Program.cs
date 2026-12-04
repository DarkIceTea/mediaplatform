using System.Text;
using MassTransit;
using MediaPlatform.Content.Api.Data;
using MediaPlatform.Content.Api.Messaging;
using MediaPlatform.ServiceDefaults.Validation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddNpgsqlDbContext<ContentDbContext>("blogdb");
builder.AddRedisDistributedCache("redis"); 

builder.Services.AddMassTransit(x =>
{
    // Transactional outbox: messages sent through the scoped ISendEndpointProvider are written to
    // the OutboxMessage table by SaveChangesAsync, in the same transaction as the data, and a
    // background service delivers them to the broker. No lost or phantom search updates.
    x.AddEntityFrameworkOutbox<ContentDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    var connectionString = builder.Configuration.GetConnectionString("messaging");

    // Same transport switch as Media.Api. Content.Api only sends (to queue:search-indexing),
    // so it works on Azure Service Bus Basic tier too.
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

if (args.Contains("--migrate"))
{
    Console.WriteLine("⏳ Start Migration blogdb...");
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();
    await db.Database.MigrateAsync();
    Console.WriteLine("✅ Migrations blogdb successfully applied!");
    return;
}

if (args.Contains("--reindex"))
{
    Console.WriteLine("⏳ Sending all posts to the search index...");
    await SearchIndexing.ReindexAsync(app.Services);
    return;
}

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ContentDbContext>().Database.Migrate();
}

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();