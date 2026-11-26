using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>U05: approval bells and mails call a note a "note", the word the site uses,
/// not "comment" — <see cref="ApprovalService.Describe"/> is the one place that names it.</summary>
public class U05Tests
{
    private static PendingChange Change(string changeType, string action) => new()
    {
        ChangeType = changeType,
        Action = action,
        TargetType = "Solution",
        TargetId = 1,
        Title = "Live",
        SubmittedBy = "Eve"
    };

    [Theory]
    [InlineData("Create", "new note")]
    [InlineData("Update", "note edit")]
    [InlineData("Delete", "note deletion")]
    public void Describe_names_a_comment_change_a_note(string action, string expected)
    {
        var text = ApprovalService.Describe(Change("Comment", action));

        Assert.Equal(expected, text);
    }

    [Fact]
    public void Describe_still_names_the_other_change_types()
    {
        Assert.Equal("new link", ApprovalService.Describe(Change("Link", "Create")));
        Assert.Equal("new attachment", ApprovalService.Describe(Change("Attachment", "Create")));
        Assert.Equal("solution edit", ApprovalService.Describe(Change("Solution", "Update")));
    }
}
