using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    // ---- System owners (contacts) ----
    public static async Task<IResult> GetSystemOwnerAsync(int id, AppDbContext db, CancellationToken ct)
    {
        var e = await db.Contacts.Where(c => c.Id == id)
            .Select(c => new { c.Id, c.ServiceName, c.Url, c.Owners, c.Category, c.Notes }).FirstOrDefaultAsync(ct);
        return e is null ? Results.NotFound() : Results.Ok(e);
    }

    /// <summary>PUT /api/v1/system-owners/{id}: a partial update. A field left out (null) stays as it is.</summary>
    public static async Task<IResult> PutSystemOwnerAsync(int id, ContactInput input, AppDbContext db, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var e = await db.Contacts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Results.NotFound();
        if (!string.IsNullOrWhiteSpace(input.ServiceName)) e.ServiceName = input.ServiceName.Trim();
        if (!string.IsNullOrWhiteSpace(input.Owners)) e.Owners = input.Owners.Trim();
        if (input.Url != null) e.Url = input.Url;
        if (input.Category != null) e.Category = input.Category;
        if (input.Notes != null) e.Notes = input.Notes;
        e.UpdatedBy = APINAME; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, e.Id, e.ServiceName);
        return Results.Ok(new { e.Id });
    }

    private static void MapV1SystemOwners(RouteGroupBuilder v1)
    {
        v1.MapGet("/system-owners", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Contacts.OrderBy(c => c.ServiceName)
                .Select(c => new { c.Id, c.ServiceName, c.Url, c.Owners, c.Category, c.Notes }).ToListAsync(ct)));

        v1.MapGet("/system-owners/{id:int}", GetSystemOwnerAsync);

        v1.MapPost("/system-owners", async (ContactInput input, AppDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (string.IsNullOrWhiteSpace(input.ServiceName) || string.IsNullOrWhiteSpace(input.Owners)) return Bad("ServiceName and Owners are required.");
            var e = new Contact
            {
                ServiceName = input.ServiceName.Trim(), Url = input.Url, Owners = input.Owners.Trim(),
                Category = input.Category, Notes = input.Notes, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            db.Contacts.Add(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.ServiceName);
            return Results.Created($"/api/v1/system-owners/{e.Id}", new { e.Id });
        });
        v1.MapPut("/system-owners/{id:int}", PutSystemOwnerAsync);
        v1.MapDelete("/system-owners/{id:int}", async (int id, AppDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var e = await db.Contacts.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (e is null) return Results.NotFound();
            db.Contacts.Remove(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.ServiceName);
            return Results.NoContent();
        });
    }
}
