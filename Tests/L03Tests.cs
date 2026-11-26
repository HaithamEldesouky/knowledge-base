using System.Text;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>
/// L03: a v1 write's Activity log row names the item written (its id and title), not id 0 and
/// "(via API)". Each test runs the real endpoint through the group's audit filter.
/// </summary>
public class L03Tests
{
    private const string Key = "l03-test-key";

    /// <summary>Tells minimal-API binding the request carries a body (a bare DefaultHttpContext says it does not).</summary>
    private sealed class HasBody : IHttpRequestBodyDetectionFeature { public bool CanHaveBody => true; }

    /// <summary>Runs the v1 endpoint for <paramref name="method"/> + <paramref name="route"/> over the test DB.</summary>
    private static async Task<int> SendAsync(TestDb t, string method, string route, string path, int? id = null, string? json = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<AppDbContext>(_ => t.As(FakeUser.Admin("Admin")));
        builder.Services.AddSingleton<IUserContext>(FakeUser.Admin("Admin"));
        builder.Services.AddSingleton<HtmlSanitizerService>();
        builder.Services.AddScoped<RevisionService>();
        builder.Services.AddScoped<ActivityService>();
        builder.Services.AddSingleton(new FeaturedVideoService(new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance)));
        var app = builder.Build();
        app.MapKbApiV1();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == route
                && e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        using var scope = app.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Method = method;
        http.Request.Path = path;
        http.Request.Headers["X-Api-Key"] = Key;
        if (id is int i) http.Request.RouteValues["id"] = i.ToString();
        if (json != null)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            http.Request.ContentType = "application/json";
            http.Request.ContentLength = bytes.Length;
            http.Request.Body = new MemoryStream(bytes);
            http.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
        }
        http.Response.Body = new MemoryStream();

        await endpoint.RequestDelegate!(http);
        return http.Response.StatusCode;
    }

    private static TestDb WriteEnabledDb()
    {
        var t = new TestDb(FakeUser.Admin("Admin"));
        var settings = t.Db.Settings.Find(1) ?? t.Db.Settings.Add(new AppSetting { Id = 1 }).Entity;
        settings.ApiEnabled = true;
        settings.ApiWriteEnabled = true;
        t.Db.ApiKeys.Add(new ApiKey { Name = "Sync", KeyHash = ApiKey.Hash(Key) });
        t.Db.SaveChanges();
        return t;
    }

    [Fact]
    public async Task Create_logs_the_new_item_id_and_title()
    {
        using var t = WriteEnabledDb();

        var status = await SendAsync(t, "POST", "/api/v1/solutions", "/api/v1/solutions",
            json: """{"title":"VPN drops","category":"Network","summary":"Fix it","contentHtml":"<p>Steps</p>"}""");

        Assert.Equal(StatusCodes.Status201Created, status);
        var created = await t.Db.Solutions.SingleAsync(s => s.Title == "VPN drops");
        var log = await t.Db.ActivityLogs.SingleAsync();
        Assert.Equal(("Created", "Solution", created.Id, "VPN drops", "API: Sync"),
            (log.Action, log.EntityType, log.EntityId, log.Title, log.UserName));
    }

    [Fact]
    public async Task Update_logs_the_item_title()
    {
        using var t = WriteEnabledDb();
        var p = new Project { Name = "Portal", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = "N/A" };
        t.Db.Projects.Add(p);
        await t.Db.SaveChangesAsync();

        var status = await SendAsync(t, "PUT", "/api/v1/projects/{id:int}", $"/api/v1/projects/{p.Id}", p.Id,
            """{"name":"Portal v2","summary":"s"}""");

        Assert.Equal(StatusCodes.Status200OK, status);
        var log = await t.Db.ActivityLogs.SingleAsync();
        Assert.Equal(("Updated", "Project", p.Id, "Portal v2"), (log.Action, log.EntityType, log.EntityId, log.Title));
    }

    [Fact]
    public async Task Delete_logs_the_removed_item_name()
    {
        using var t = WriteEnabledDb();
        var c = new Contact { ServiceName = "Payroll", Owners = "HR" };
        t.Db.Contacts.Add(c);
        await t.Db.SaveChangesAsync();
        var id = c.Id;

        var status = await SendAsync(t, "DELETE", "/api/v1/system-owners/{id:int}", $"/api/v1/system-owners/{id}", id);

        Assert.Equal(StatusCodes.Status204NoContent, status);
        var log = await t.Db.ActivityLogs.SingleAsync();
        Assert.Equal(("Deleted", "Contact", id, "Payroll"), (log.Action, log.EntityType, log.EntityId, log.Title));
    }
}
