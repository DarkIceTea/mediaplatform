using System.Text;
using MassTransit;
using MediaPlatform.Identity.Api.Data;
using MediaPlatform.Identity.Api.Entities;
using MediaPlatform.Identity.Api.Messaging;
using MediaPlatform.Identity.Api.Services;
using MediaPlatform.ServiceDefaults.Validation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddNpgsqlDbContext<AuthDbContext>("identitydb");

builder.Services.AddIdentity<User, IdentityRole<Guid>>(options =>
{
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
    options.Password.RequiredLength = 6;
})
.AddEntityFrameworkStores<AuthDbContext>()
.AddDefaultTokenProviders();

builder.Services.AddScoped<JwtTokenService>();

builder.Services.AddMassTransit(x =>
{
    // Transactional outbox: UserIndexed is stored by the same SaveChangesAsync as the user
    // (see AuthController.Register) and delivered to queue:search-indexing in the background.
    x.AddEntityFrameworkOutbox<AuthDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    var connectionString = builder.Configuration.GetConnectionString("messaging");

    // Same transport switch as Media.Api; Identity.Api only sends, so Azure Service Bus Basic works.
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
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
})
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
        OnMessageReceived = context =>
        {
            if (context.Request.Cookies.TryGetValue("jwt", out var token))
            {
                context.Token = token;
            }
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddRequestValidation(typeof(Program).Assembly);
builder.Services.AddEndpointsApiExplorer();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 500 * 1024 * 1024);

var app = builder.Build();

if (args.Contains("--migrate"))
{
    Console.WriteLine("⏳ Start Migration identitydb...");
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    await db.Database.MigrateAsync();
    Console.WriteLine("✅ Migrations identitydb successfully applied!");
    return; 
}

if (args.Contains("--reindex"))
{
    Console.WriteLine("⏳ Sending all users to the search index...");
    await SearchIndexing.ReindexAsync(app.Services);
    return;
}

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.Migrate();
}

app.MapDefaultEndpoints();


app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();