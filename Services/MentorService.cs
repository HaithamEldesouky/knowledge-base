using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Whose roadmap a request is for. <see cref="Username"/> is null when a mentor or admin
/// has picked nobody yet — they have no checklist of their own, so there is nothing to show or tick.
/// <see cref="Denied"/> means they asked for a newcomer they may not track.</summary>
public readonly record struct RoadmapTarget(string? Username, bool Denied);

/// <summary>Newcomer ↔ mentor pairing: the admin's assignments, the mentor's view of their
/// newcomers' progress, the handover confirmation, and telling the mentor as steps are completed
/// (bell always, mail when they have an address). Assignment and handover are not content changes,
/// so they never go through approval.</summary>
public sealed class MentorService
{
    /// <summary>The mentor's view, linked from every mentor notification.</summary>
    public const string MenteesUrl = "/GetStarted/Mentees";

    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly EmailService _email;
    private readonly NotificationService _notifications;
    private readonly RoadmapPlan _plan;

    public MentorService(AppDbContext db, IUserContext user, EmailService email,
        NotificationService notifications, RoadmapPlan plan)
    {
        _db = db; _user = user; _email = email; _notifications = notifications; _plan = plan;
    }

    /// <summary>May the current user see newcomers' progress and confirm a handover?</summary>
    public bool CanMentor => _user.IsMentor || _user.IsAdmin;

    /// <summary>Is the current user themselves a newcomer — someone an admin paired with a mentor?
    /// A mentor or admin who is not one has no roadmap of their own to tick, only newcomers to follow.</summary>
    private Task<bool> IsNewcomerAsync(CancellationToken ct = default) =>
        _db.MentorAssignments.AnyAsync(a => a.NewcomerUsername == _user.Username, ct);

    /// <summary>Whose roadmap the current user may open and tick: their own, the newcomers assigned
    /// to them if they mentor, and anyone's if they are an admin. The one gate for both reading and
    /// changing someone's progress — a mentor may not reach a newcomer who isn't theirs.</summary>
    private Task<bool> CanTrackAsync(string? newcomerUsername, CancellationToken ct = default) =>
        CanTrackAsync(_db, _user, newcomerUsername, ct);

    /// <summary>The rule behind <see cref="CanTrackAsync(string?, CancellationToken)"/>, for a static
    /// endpoint handler that has the DbContext and user but no MentorService (step file download).</summary>
    public static async Task<bool> CanTrackAsync(AppDbContext db, IUserContext user, string? newcomerUsername, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newcomerUsername)) return false;
        if (string.Equals(newcomerUsername, user.Username, StringComparison.OrdinalIgnoreCase)) return true;
        if (user.IsAdmin) return true;
        if (!user.IsMentor) return false;
        return await db.MentorAssignments.AnyAsync(
            a => a.NewcomerUsername == newcomerUsername && a.MentorUsername == user.Username, ct);
    }

    /// <summary>May <paramref name="user"/> add or remove files on this newcomer step? A template step
    /// (no newcomer) is any admin's or mentor's to manage; a step tailored for one newcomer only theirs
    /// who may also track that newcomer — an admin or that newcomer's own mentor.</summary>
    public static async Task<bool> CanManageStepAsync(AppDbContext db, IUserContext user, RoadmapItem step, CancellationToken ct = default)
    {
        if (!RoadmapService.CanManage(user)) return false;
        return step.IsTemplate || await CanTrackAsync(db, user, step.NewcomerUsername, ct);
    }

    /// <summary>Whose checklist a <c>?newcomer=</c> asks for. An explicit name must pass
    /// <see cref="CanTrackAsync"/>; without one you get your own, unless you are here to supervise
    /// rather than to learn — a mentor or admin who is not a newcomer picks whose to open.</summary>
    public async Task<RoadmapTarget> ResolveTargetAsync(string? requested, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(requested)) return await ResolveRequestedAsync(requested, ct);

        if (!CanMentor || await IsNewcomerAsync(ct)) return new RoadmapTarget(_user.Username, false);
        return new RoadmapTarget(null, false);
    }

    /// <summary>Whose roadmap a mentor or admin may tailor. Unlike <see cref="ResolveTargetAsync"/>
    /// this never falls back to the caller's own checklist: without an explicit newcomer the answer
    /// is "nobody", which the manage page reads as the shared template.</summary>
    public async Task<RoadmapTarget> ResolveTailorTargetAsync(string? requested, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(requested)) return new RoadmapTarget(null, false);
        return await ResolveRequestedAsync(requested, ct);
    }

    /// <summary>An explicit <c>?newcomer=</c>, matched to a real account ignoring case and returned as
    /// the stored username — ticks and steps are keyed on it, so "Ned" must become "ned". An unknown
    /// name is refused like one the caller may not track.</summary>
    private async Task<RoadmapTarget> ResolveRequestedAsync(string requested, CancellationToken ct)
    {
        var lowered = requested.Trim().ToLower();
        var stored = await _db.Users.Where(u => u.Username.ToLower() == lowered)
            .Select(u => u.Username).FirstOrDefaultAsync(ct);
        if (stored is null) return new RoadmapTarget(null, true);
        return await CanTrackAsync(stored, ct) ? new RoadmapTarget(stored, false) : new RoadmapTarget(null, true);
    }

    /// <summary>A newcomer's display name, for the header over someone else's checklist.</summary>
    public async Task<string> DisplayNameAsync(string username, CancellationToken ct = default) =>
        await _db.Users.Where(u => u.Username == username).Select(u => u.DisplayName).FirstOrDefaultAsync(ct)
        ?? username;

    /// <summary>Every pairing, for the admin's assign UI. Admin only.</summary>
    public Task<List<MentorAssignment>> AssignmentsAsync(CancellationToken ct = default)
    {
        if (!_user.IsAdmin) throw new InvalidOperationException("Only admins can see mentor assignments.");
        return _db.MentorAssignments.OrderBy(a => a.NewcomerUsername).ToListAsync(ct);
    }

    /// <summary>Pair a newcomer with a mentor, replacing any earlier mentor. Admin only.</summary>
    public async Task AssignAsync(string newcomerUsername, string mentorUsername, CancellationToken ct = default)
    {
        if (!_user.IsAdmin) throw new InvalidOperationException("Only admins can assign mentors.");
        var newcomer = await _db.Users.FindAsync(new object?[] { newcomerUsername }, ct)
            ?? throw new InvalidOperationException("Pick a newcomer.");
        var mentor = await _db.Users.FindAsync(new object?[] { mentorUsername }, ct)
            ?? throw new InvalidOperationException("Pick a mentor.");
        if (!mentor.IsMentor) throw new InvalidOperationException($"{mentor.DisplayName} doesn't hold the Mentor capability.");
        if (newcomer.Username == mentor.Username) throw new InvalidOperationException("A newcomer can't mentor themselves.");

        var existing = await _db.MentorAssignments.FirstOrDefaultAsync(a => a.NewcomerUsername == newcomer.Username, ct);
        if (existing?.MentorUsername == mentor.Username) return;
        if (existing is not null)
        {
            _db.MentorAssignments.Remove(existing);
            await _db.SaveChangesAsync(ct); // free the unique newcomer index before re-adding
        }
        // A new mentor takes over the same newcomer, so deadlines keep counting from the day they were first paired.
        _db.MentorAssignments.Add(new MentorAssignment
        {
            NewcomerUsername = newcomer.Username, MentorUsername = mentor.Username,
            AssignedAt = existing?.AssignedAt ?? DateTime.UtcNow,
            // The handover and mail bookkeeping belongs to the newcomer's progress, so it moves with them.
            HandoverConfirmedAt = existing?.HandoverConfirmedAt,
            HandoverEmailedAt = existing?.HandoverEmailedAt,
            NotifiedStepIds = existing?.NotifiedStepIds ?? string.Empty
        });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Remove a pairing. Admin only.</summary>
    public async Task UnassignAsync(int id, CancellationToken ct = default)
    {
        if (!_user.IsAdmin) throw new InvalidOperationException("Only admins can remove mentor assignments.");
        var a = await _db.MentorAssignments.FindAsync(new object?[] { id }, ct);
        if (a is null) return;
        _db.MentorAssignments.Remove(a);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The current mentor's newcomers with their progress — every pairing for an admin.</summary>
    public async Task<List<MenteeProgress>> MenteesAsync(CancellationToken ct = default)
    {
        if (!CanMentor) throw new InvalidOperationException("Only mentors can see newcomers' progress.");
        var me = _user.Username;
        var all = _user.IsAdmin;
        var assignments = await _db.MentorAssignments
            .Where(a => all || a.MentorUsername == me)
            .OrderBy(a => a.NewcomerUsername).ToListAsync(ct);

        var names = await _db.Users.ToDictionaryAsync(u => u.Username, u => u.DisplayName, ct);
        var result = new List<MenteeProgress>();
        foreach (var a in assignments) result.Add(await ProgressAsync(a, names, ct));
        return result;
    }

    /// <summary>The mentor signs off a newcomer who has completed every step.</summary>
    public async Task ConfirmHandoverAsync(int id, CancellationToken ct = default)
    {
        var a = await _db.MentorAssignments.FindAsync(new object?[] { id }, ct);
        if (a is null || !CanMentor || !(_user.IsAdmin || a.MentorUsername == _user.Username))
            throw new InvalidOperationException("Only the newcomer's mentor can confirm the handover.");
        if (a.HandoverConfirmedAt is not null) return;
        if (!(await ProgressAsync(a, ct)).AllDone)
            throw new InvalidOperationException("The handover can be confirmed once every step is complete.");

        a.HandoverConfirmedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>A newcomer just ticked a step: tell their mentor once per step, and once more when
    /// the roadmap reaches 100%. The bell always rings; mail goes only to a mentor with an address.
    /// Silent when the newcomer has no mentor, and when <paramref name="actor"/> is the mentor
    /// themselves — they ticked it on the newcomer's behalf and needn't be told what they just did.
    /// A mentor's tick still records the step as notified and still runs the handover check, so the
    /// "ready for handover" notice goes out when the mentor ticks the last step.</summary>
    public async Task StepCompletedAsync(string newcomerUsername, int itemId, string? actor = null, CancellationToken ct = default)
    {
        var a = await _db.MentorAssignments.FirstOrDefaultAsync(x => x.NewcomerUsername == newcomerUsername, ct);
        if (a is null) return;
        var byMentor = actor is not null && string.Equals(actor, a.MentorUsername, StringComparison.OrdinalIgnoreCase);
        var progress = await ProgressAsync(a, ct);
        var mentorEmail = await _db.Users.Where(u => u.Username == a.MentorUsername).Select(u => u.Email).FirstOrDefaultAsync(ct);

        // A tailored copy is recorded under its template step's id, so tailoring or resetting a
        // step the mentor already heard about does not mail them about it a second time.
        var item = await _db.RoadmapItems.Where(i => i.Id == itemId)
            .Select(i => new { i.Title, i.TemplateItemId }).FirstOrDefaultAsync(ct);
        var key = (item?.TemplateItemId ?? itemId).ToString();
        var notified = a.NotifiedStepIds.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var isNew = notified.Add(key);
        if (isNew)
        {
            a.NotifiedStepIds = string.Join(",", notified);
            await _db.SaveChangesAsync(ct);
        }
        if (isNew && !byMentor)
        {
            var step = item?.Title ?? "a step";
            await _notifications.NotifyAsync(new[] { a.MentorUsername },
                $"{progress.NewcomerName} completed “{step}” ({progress.Done} of {progress.Total})", MenteesUrl, ct);
            if (!string.IsNullOrWhiteSpace(mentorEmail))
                await _email.NotifyMentorStepAsync(mentorEmail, progress.NewcomerName, step, progress.Done, progress.Total, MenteesUrl);
        }

        if (progress.AllDone && a.HandoverEmailedAt is null)
        {
            a.HandoverEmailedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _notifications.NotifyAsync(new[] { a.MentorUsername },
                $"{progress.NewcomerName} completed the whole roadmap — ready for handover", MenteesUrl, ct);
            if (!string.IsNullOrWhiteSpace(mentorEmail))
                await _email.NotifyMentorHandoverAsync(mentorEmail, progress.NewcomerName, MenteesUrl);
        }
    }

    private async Task<MenteeProgress> ProgressAsync(MentorAssignment a, CancellationToken ct)
    {
        var names = await _db.Users.Where(u => u.Username == a.NewcomerUsername || u.Username == a.MentorUsername)
            .ToDictionaryAsync(u => u.Username, u => u.DisplayName, ct);
        return await ProgressAsync(a, names, ct);
    }

    // Counted over this newcomer's own steps — the template as their mentor tailored it for them.
    private async Task<MenteeProgress> ProgressAsync(MentorAssignment a, Dictionary<string, string> names, CancellationToken ct)
    {
        var (done, total) = await _plan.CountsAsync(a.NewcomerUsername, ct);
        var overdue = await _plan.OverdueAsync(a.NewcomerUsername, DateTime.UtcNow, ct);
        return new MenteeProgress(a, names.GetValueOrDefault(a.NewcomerUsername) ?? a.NewcomerUsername,
            names.GetValueOrDefault(a.MentorUsername) ?? a.MentorUsername, done, total, overdue);
    }
}
