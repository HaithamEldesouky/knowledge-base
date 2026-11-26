using System.Xml.Linq;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tests;

/// <summary>
/// Guards the request size limits: Kestrel, IIS in-process and IIS request filtering all default
/// to about 28.6 MB, which cuts off an upload and loses every file in it. Each must let a request
/// carrying one file at the 200 MB design limit through.
/// </summary>
public class M08Tests
{
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKbServices(new TempEnv());
        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddKbServices_raises_kestrel_request_limit_above_the_file_limit()
    {
        using var sp = Services();

        var limit = sp.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize;

        Assert.Equal(ServiceRegistration.MaxRequestBytes, limit);
        Assert.True(limit > FileStorageService.MaxBytes);
    }

    [Fact]
    public void AddKbServices_raises_iis_request_limit_above_the_file_limit()
    {
        using var sp = Services();

        var limit = sp.GetRequiredService<IOptions<IISServerOptions>>().Value.MaxRequestBodySize;

        Assert.Equal(ServiceRegistration.MaxRequestBytes, limit);
    }

    private static XDocument WebConfig()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ITKnowledgeBase.csproj")))
            dir = dir.Parent;
        return XDocument.Load(Path.Combine(dir?.FullName ?? ".", "web.config"));
    }

    [Fact]
    public void WebConfig_lets_the_largest_upload_through_iis_request_filtering()
    {
        var limit = (long)WebConfig().Descendants("requestLimits").Single().Attribute("maxAllowedContentLength")!;

        Assert.Equal(ITKnowledgeBase.Endpoints.ApiEndpoints.MaxRestoreBytes, limit);
        Assert.True(limit >= ITKnowledgeBase.Endpoints.ApiEndpoints.MaxPackageBytes);
        Assert.True(limit > ServiceRegistration.MaxRequestBytes);
    }

    // A <location path="api/..."> block takes that path away from the aspNetCore handler on IIS:
    // the request goes to the static-file handler and answers 404.0 (Win32 2). That broke Restore
    // in 2.9 - 2.9.3, and Kestrel-based tests cannot see it, so guard the file's shape instead.
    [Fact]
    public void WebConfig_has_no_per_path_location_blocks()
    {
        var paths = WebConfig().Descendants("location").Select(l => (string?)l.Attribute("path")).ToList();

        Assert.Equal(new[] { "." }, paths);
    }
}
