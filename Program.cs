using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

var authMode = string.IsNullOrWhiteSpace(builder.Configuration["Auth:Mode"]) ? "Local" : builder.Configuration["Auth:Mode"]!;
var localAuth = string.Equals(authMode, "Local", StringComparison.OrdinalIgnoreCase);
var windowsAuth = string.Equals(authMode, "Windows", StringComparison.OrdinalIgnoreCase);

// --- Services ---
builder.Services.AddRazorPages(options =>
{
    if (localAuth)
    {
        options.Conventions.AuthorizeFolder("/");
        options.Conventions.AllowAnonymousToPage("/Account/Login");
        options.Conventions.AllowAnonymousToPage("/Error");
    }
});
builder.Services.AddKbServices(builder.Environment);

// --- Authentication ---
if (windowsAuth)
{
    builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
    builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(
        new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser().Build());
}
else if (localAuth)
{
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.LogoutPath = "/Account/Logout";
            options.AccessDeniedPath = "/AccessDenied";
            // Idle session timeout (sliding): a normal sign-in stays alive while you're active
            // and expires after this long idle. Configurable via Auth:SessionIdleMinutes (default 1h).
            // "Keep me logged in" overrides this with a long persistent cookie (set in Login).
            var idleMinutes = builder.Configuration.GetValue<int?>("Auth:SessionIdleMinutes") ?? 60;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(idleMinutes);
            options.SlidingExpiration = true;
            // A deleted user's cookie stops working on its next request.
            options.Events.OnValidatePrincipal = SessionValidator.ValidateAsync;
        });
    builder.Services.AddAuthorization();
}

var app = builder.Build();

// --- Apply migrations / create the database on startup ---
app.InitializeDatabase();

// --- HTTP pipeline ---
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

var requireLogin = windowsAuth || localAuth;

// Reports became Tasks and Reports (/TaskReports): keep bookmarks and stored notification links working.
app.Use(async (ctx, next) =>
{
    var p = ctx.Request.Path;
    if (p.StartsWithSegments("/Reports", StringComparison.OrdinalIgnoreCase, out var rest))
    {
        ctx.Response.Redirect("/TaskReports" + rest + ctx.Request.QueryString, permanent: true);
        return;
    }
    await next();
});

app.UseRouting();
app.UseRateLimiter();
if (requireLogin) app.UseAuthentication();
app.UseAuthorization();

// Gate uploaded media (/media) behind login so attachments/images aren't public.
// Runs after authentication so the user identity is known; wwwroot assets stay public.
if (requireLogin)
{
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/media") && ctx.User?.Identity?.IsAuthenticated != true)
        {
            ctx.Response.Redirect("/Account/Login");
            return;
        }
        await next();
    });

    // A temporary-password sign-in reaches nothing but Change password until it is changed.
    app.Use(async (ctx, next) =>
    {
        if (ctx.User.HasClaim(c => c.Type == ChangePasswordModel.MustChangeClaimType)
            && !ChangePasswordModel.ReachableWhileMustChange(ctx.Request.Path))
        {
            ctx.Response.Redirect("/Account/ChangePassword");
            return;
        }
        await next();
    });

    // A signed-in user without the Read capability keeps their account — they can still change
    // their password and sign out — but reaches no content. One gate here rather than a repeated
    // check in every page handler and read endpoint.
    app.Use(async (ctx, next) =>
    {
        var user = ctx.RequestServices.GetRequiredService<IUserContext>();
        var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
        if (await ReadGate.RefusesAsync(ctx.Request.Path, user, db, ctx.RequestAborted))
        {
            var home = ctx.RequestServices.GetRequiredService<HomePage>();
            ctx.Response.Redirect(await home.RefusedRedirectAsync(ctx.Request.Path, user, ctx.RequestAborted));
            return;
        }
        await next();
    });
}

// Serve uploaded media from App_Data/uploads at the /media path.
var uploadRoot = app.Services.GetRequiredService<FileStorageService>().UploadRoot;
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadRoot),
    RequestPath = "/media",
    ContentTypeProvider = FileStorageService.MediaContentTypes()
});

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// Minimal-API endpoints (uploads, attachments, thumbnail, downloads, suggest, backup)
// live in Endpoints/ApiEndpoints.cs.
app.MapKbApi(requireLogin);
app.MapKbApiV1();

app.Run();
