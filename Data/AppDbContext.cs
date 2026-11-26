using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Data;

public class AppDbContext : DbContext
{
    private readonly IUserContext? _user;

    public AppDbContext(DbContextOptions<AppDbContext> options, IUserContext user) : base(options)
        => _user = user;

    // Draft visibility: a draft is visible only to the editor working on it (its UpdatedBy),
    // to admins, and to the seeder (no user). Everyone else sees only published items.
    private bool SeeAllDrafts => _user is null || _user.IsAdmin;
    private string CurrentEditor => _user?.Name ?? "";

    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Solution> Solutions => Set<Solution>();
    public DbSet<Script> Scripts => Set<Script>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Revision> Revisions => Set<Revision>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<TaskReport> TaskReports => Set<TaskReport>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<ItemLink> Links => Set<ItemLink>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<UserList> UserLists => Set<UserList>();
    public DbSet<UserListItem> UserListItems => Set<UserListItem>();
    public DbSet<ProjectEditor> ProjectEditors => Set<ProjectEditor>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ContentEmbedding> ContentEmbeddings => Set<ContentEmbedding>();
    public DbSet<RoadmapItem> RoadmapItems => Set<RoadmapItem>();
    public DbSet<RoadmapProgress> RoadmapProgress => Set<RoadmapProgress>();
    public DbSet<MentorAssignment> MentorAssignments => Set<MentorAssignment>();
    public DbSet<PendingChange> PendingChanges => Set<PendingChange>();
    public DbSet<CardApprover> CardApprovers => Set<CardApprover>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // A script's link to a solution is optional; if the solution is deleted,
        // keep the script but null out the link.
        modelBuilder.Entity<Script>()
            .HasOne(s => s.Solution)
            .WithMany(sol => sol.Scripts)
            .HasForeignKey(s => s.SolutionId)
            .OnDelete(DeleteBehavior.SetNull);

        // Optional links to a project (also SetNull on project delete).
        modelBuilder.Entity<Script>()
            .HasOne(s => s.Project)
            .WithMany(p => p.Scripts)
            .HasForeignKey(s => s.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Solution>()
            .HasOne(s => s.Project)
            .WithMany(p => p.Solutions)
            .HasForeignKey(s => s.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<TaskReport>()
            .HasOne(r => r.Project)
            .WithMany()
            .HasForeignKey(r => r.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        // Draft visibility: a draft is visible only to its last editor (UpdatedBy) or an admin.
        modelBuilder.Entity<Project>().HasQueryFilter(e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor);
        modelBuilder.Entity<Solution>().HasQueryFilter(e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor);
        modelBuilder.Entity<Script>().HasQueryFilter(e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor);
        modelBuilder.Entity<TaskReport>().HasQueryFilter(e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor);
        modelBuilder.Entity<Request>().HasQueryFilter(e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor);

        modelBuilder.Entity<Solution>().HasIndex(s => s.Category);
        modelBuilder.Entity<TaskReport>().HasIndex(r => r.Category);
        modelBuilder.Entity<Request>().HasIndex(r => r.Category);
        modelBuilder.Entity<Contact>().HasIndex(c => c.ServiceName);
        modelBuilder.Entity<ItemLink>().HasIndex(l => new { l.FromType, l.FromId, l.ToType, l.ToId }).IsUnique();
        modelBuilder.Entity<ItemLink>().HasIndex(l => new { l.ToType, l.ToId });
        modelBuilder.Entity<Notification>().HasIndex(n => new { n.Username, n.IsRead });
        modelBuilder.Entity<UserList>().HasIndex(l => l.Username);
        modelBuilder.Entity<UserListItem>()
            .HasOne(i => i.List).WithMany(l => l.Items)
            .HasForeignKey(i => i.ListId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UserListItem>().HasIndex(i => new { i.ListId, i.ItemType, i.ItemId }).IsUnique();
        modelBuilder.Entity<ProjectEditor>()
            .HasOne(e => e.Project).WithMany(p => p.Editors)
            .HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ProjectEditor>().HasIndex(e => new { e.ProjectId, e.Username }).IsUnique();
        modelBuilder.Entity<Favorite>().HasIndex(f => new { f.Username, f.ItemType, f.ItemId }).IsUnique();
        modelBuilder.Entity<ActivityLog>().HasIndex(a => a.When);
        modelBuilder.Entity<Comment>().HasIndex(c => new { c.ItemType, c.ItemId });
        modelBuilder.Entity<Attachment>().HasIndex(a => new { a.OwnerType, a.OwnerId });
        modelBuilder.Entity<Revision>().HasIndex(r => new { r.EntityType, r.EntityId });
        modelBuilder.Entity<ContentEmbedding>().HasIndex(e => new { e.EntityType, e.EntityId }).IsUnique();
        modelBuilder.Entity<RoadmapItem>().HasIndex(r => r.SortOrder);
        // A step is the template's or one newcomer's; RoadmapPlan resolves a newcomer's rows by both.
        modelBuilder.Entity<RoadmapItem>().Ignore(r => r.IsTemplate);
        modelBuilder.Entity<RoadmapItem>().HasIndex(r => new { r.NewcomerUsername, r.TemplateItemId });
        modelBuilder.Entity<RoadmapProgress>().HasIndex(p => new { p.Username, p.RoadmapItemId }).IsUnique();
        modelBuilder.Entity<MentorAssignment>().HasIndex(a => a.NewcomerUsername).IsUnique();
        modelBuilder.Entity<MentorAssignment>().HasIndex(a => a.MentorUsername);
        modelBuilder.Entity<PendingChange>().HasIndex(c => new { c.Status, c.TargetType, c.TargetId });
        modelBuilder.Entity<PendingChange>().HasIndex(c => c.SubmittedAt);
        modelBuilder.Entity<CardApprover>().HasKey(a => a.Card);
    }
}
