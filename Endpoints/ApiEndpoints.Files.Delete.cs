using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;

namespace ITKnowledgeBase.Endpoints;

// Attachment delete, mapped in MapFiles. Content items: the Delete capability (and a project's
// access list), and a non-admin's removal waits for approval. Newcomer steps: admins and
// mentors, applied directly.
public static partial class ApiEndpoints
{
    /// <summary>The attachment delete handler.
    /// <para>The Read gate lets a mentor without Read reach this endpoint for step files, so a
    /// content item's file still needs Read here: 403 without it.</para></summary>
    public static async Task<IResult> DeleteAttachmentAsync(int id, AppDbContext db, FileStorageService storage,
        IUserContext user, ApprovalService approvals, ActivityService activity, CancellationToken ct)
    {
        var att = await db.Attachments.FindAsync(new object[] { id }, ct);
        if (att is null) return Results.NotFound();
        var step = att.OwnerType == RoadmapService.OwnerType;
        if (step ? !RoadmapService.CanManage(user) : !user.CanDelete) return Results.StatusCode(403);
        if (!step && !user.CanRead) return Results.StatusCode(403);
        // A step tailored for one newcomer: only an admin or that newcomer's own mentor.
        if (step && await db.RoadmapItems.FindAsync(new object[] { att.OwnerId }, ct) is { } stepItem
            && !await MentorService.CanManageStepAsync(db, user, stepItem, ct))
            return Results.StatusCode(403);
        // A project's files follow its access list, as its Edit page does.
        if (!step && !await ProjectAccess.MayEditAsync(db, att.OwnerType, att.OwnerId, user, ct))
            return Results.StatusCode(403);

        if (!step && await approvals.RequiresApprovalAsync(att.OwnerType, ct))
        {
            // Titled with the item, named by the file in the payload — as an upload is.
            await approvals.SubmitAsync(ApprovalService.AttachmentChangeType, "Delete", att.OwnerType, att.OwnerId,
                await db.ResolveTitleAsync(att.OwnerType, att.OwnerId, ignoreFilters: true, ct) ?? att.OwnerType,
                new { AttachmentId = att.Id, att.FileName, att.SizeBytes }, ct: ct);
            return Results.Ok(new { pending = true, message = ApprovalService.SubmittedDeleteMessage });
        }

        var local = storage.LocalPath(att.Url);
        try { if (File.Exists(local)) File.Delete(local); } catch { /* ignore */ }
        db.Attachments.Remove(att);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("Deleted", "Attachment", att.OwnerId, att.FileName);
        return Results.Ok(new { ok = true });
    }
}
