using System.Threading.RateLimiting;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tests;

/// <summary>R21: a rate-limited v1 API request should carry a Retry-After header and a short JSON
/// body instead of an empty 429, so a well-behaved client knows when to retry.</summary>
public class R21Tests
{
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKbServices(new TempEnv());
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task OnRejected_sets_retry_after_and_a_json_body()
    {
        using var sp = Services();
        var options = sp.GetRequiredService<IOptions<RateLimiterOptions>>().Value;
        Assert.NotNull(options.OnRejected);

        using var limiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 1,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
        limiter.AttemptAcquire().Dispose();
        var lease = limiter.AttemptAcquire();
        Assert.False(lease.IsAcquired);

        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        var context = new OnRejectedContext { HttpContext = http, Lease = lease };

        await options.OnRejected(context, CancellationToken.None);

        Assert.Equal("60", http.Response.Headers.RetryAfter.ToString());
        Assert.Contains("application/json", http.Response.ContentType);

        http.Response.Body.Position = 0;
        var body = await new StreamReader(http.Response.Body).ReadToEndAsync();
        Assert.Contains("Too many requests", body);
    }
}
