using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>Per-project permissions: the owner, the users they allow, and admins may edit.
/// Projects with no owner (N/A, or legacy blank) stay editable by any user who may write, until an owner
/// is assigned. The list narrows the global Write capability and never widens it — being named
/// on a project grants nothing to someone who may not write at all.</summary>
public static class ProjectAccess
{
    private static bool Same(string? a, string? b) => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Can this user edit the project's content? Requires <c>project.Editors</c> to be loaded.</summary>
    public static bool CanEdit(Project p, IUserContext user)
        => user.IsAdmin
           || (user.CanWrite
               && (Same(p.OwnerUsername, user.Username)
                   || p.Editors.Any(e => Same(e.Username, user.Username))
                   || !OwnerRef.HasOwner(p.OwnerUsername)));

    /// <summary>Projects are access-gated; the other content types only need the Write capability,
    /// which the caller checks.</summary>
    public static bool MayEdit(IContentItem item, IUserContext user)
        => item is not Project project || CanEdit(project, user);

    /// <summary>The same gate by type and id, for endpoints that change what hangs off an item
    /// (attachments, cross-links) without loading it. Any type but Project passes. The project is
    /// loaded whatever its draft state, so a draft is refused (403) rather than not found; a project
    /// that does not exist is refused too.</summary>
    public static async Task<bool> MayEditAsync(AppDbContext db, string type, int id, IUserContext user,
        CancellationToken ct = default)
    {
        if (type != "Project") return true;
        return await db.FindEditableAsync(type, id, ignoreFilters: true, ct) is Project project
               && CanEdit(project, user);
    }

    /// <summary>Can this user change the owner and the allowed-editor list? (Owner or admin.)</summary>
    public static bool CanManage(Project p, IUserContext user)
        => user.IsAdmin
           || (user.CanWrite
               && (Same(p.OwnerUsername, user.Username) || !OwnerRef.HasOwner(p.OwnerUsername)));
}
