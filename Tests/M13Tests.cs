using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Tests;

public class M13Tests
{
    [Fact]
    public async Task Reassigning_a_mentor_keeps_the_handover_state()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var emailed = new DateTime(2026, 9, 10, 8, 0, 0, DateTimeKind.Utc);
        var confirmed = new DateTime(2026, 9, 11, 8, 0, 0, DateTimeKind.Utc);
        t.Db.Users.AddRange(
            new AppUser { Username = "ned", DisplayName = "Ned", PasswordHash = "x" },
            new AppUser { Username = "mia", DisplayName = "Mia", PasswordHash = "x", IsMentor = true },
            new AppUser { Username = "max", DisplayName = "Max", PasswordHash = "x", IsMentor = true });
        t.Db.MentorAssignments.Add(new MentorAssignment
        {
            NewcomerUsername = "ned", MentorUsername = "mia", NotifiedStepIds = "1,2",
            HandoverEmailedAt = emailed, HandoverConfirmedAt = confirmed
        });
        await t.Db.SaveChangesAsync();
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"), null!);

        await kit.Mentors.AssignAsync("ned", "max");

        var a = await t.Db.MentorAssignments.SingleAsync();
        Assert.Equal("max", a.MentorUsername);
        Assert.Equal("1,2", a.NotifiedStepIds);
        Assert.Equal(emailed, a.HandoverEmailedAt);
        Assert.Equal(confirmed, a.HandoverConfirmedAt);
    }
}
