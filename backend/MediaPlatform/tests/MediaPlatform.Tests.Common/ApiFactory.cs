using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MediaPlatform.Tests.Common;

/// <summary>
/// Hosts a service's real Program in memory. Runs in the Development environment, so the service's
/// own startup migration creates the schema (the same migrations the k8s Job applies).
/// </summary>
public abstract class ApiFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    /// <summary>Connection strings and other settings, read by Program.cs before Build().</summary>
    protected abstract IEnumerable<KeyValuePair<string, string?>> Settings { get; }

    /// <summary>Hook for replacing infrastructure services (HTTP handlers, storage, ...).</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services) { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // UseSetting (not ConfigureAppConfiguration): values must be visible to the top-level
        // statements in Program.cs, which read connection strings and JwtSettings before Build().
        foreach (var (key, value) in TestJwt.Settings.Concat(Settings))
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(ConfigureTestServices);
    }

    /// <summary>Client that sends the given user's JWT in the <c>jwt</c> cookie, like the browser does.</summary>
    public HttpClient CreateClientFor(TestUser user)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{TestJwt.CookieName}={TestJwt.CreateToken(user)}");
        return client;
    }

    public HttpClient CreateAnonymousClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
}

public static class HttpTestExtensions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<T> ReadJsonAsync<T>(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<T>(Json);
        return body ?? throw new InvalidOperationException("Response body was empty.");
    }

    /// <summary>Reads the <c>errors</c> dictionary of a 400 ValidationProblemDetails.</summary>
    public static async Task<Dictionary<string, string[]>> ReadValidationErrorsAsync(this HttpResponseMessage response)
    {
        var problem = await response.ReadJsonAsync<ValidationProblem>();
        return problem.Errors;
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
