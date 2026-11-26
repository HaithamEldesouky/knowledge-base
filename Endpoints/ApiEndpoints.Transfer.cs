using ITKnowledgeBase.Services;

namespace ITKnowledgeBase.Endpoints;

// Export one article as a zip (a Word file plus its media). Anyone who can read the article may download it;
// importing is a handler on each Create page.
public static partial class ApiEndpoints
{
    private static void MapTransfer(WebApplication app, bool requireLogin)
    {
        var epExport = app.MapGet("/export/{type}/{id:int}", async (string type, int id, ArticleTransferService transfer, CancellationToken ct) =>
        {
            if (!ArticleTransferService.CanTransfer(type)) return Results.NotFound();
            return await transfer.ExportAsync(type, id, ct) is { } file
                ? Results.File(file.Bytes, "application/zip", file.FileName)
                : Results.NotFound();
        });
        if (requireLogin) epExport.RequireAuthorization();
    }
}
