using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Approvals;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>
/// The Approvals table shows a change the way the form does: fields by their form names, rich text
/// flagged for rendering, and people by name rather than login.
/// </summary>
public class ApprovalDiffTests
{
    private static PendingChange Change(string type, string payload, string? before = null) => new()
    {
        ChangeType = type, Action = before is null ? "Create" : "Edit", TargetType = type,
        Title = "T", PayloadJson = payload, BeforeJson = before, SubmittedBy = "Jane Doe",
    };

    private static readonly Dictionary<string, string> Names = new()
    {
        ["jane.doe"] = "Jane Doe", ["john.smith"] = "John Smith",
    };
    private static string NameOf(string login) => Names.TryGetValue(login.ToLowerInvariant(), out var n) ? n : login;

    [Fact]
    public void The_owner_and_the_editors_read_as_names()
    {
        var change = Change("Project",
            $$"""{"OwnerUsername":"jane.doe","{{ApprovalService.EditorsKey}}":["john.smith","someone.gone"]}""",
            $$"""{"OwnerUsername":"N/A","{{ApprovalService.EditorsKey}}":[]}""");

        var diffs = IndexModel.DiffOf(change, NameOf);

        var owner = diffs.Single(d => d.Field == "Project owner");
        Assert.Equal("N/A", owner.Before);
        Assert.Equal("Jane Doe", owner.After);
        Assert.Equal("John Smith, someone.gone", diffs.Single(d => d.Field == "Project editors").After);
    }

    [Fact]
    public void Without_names_the_login_is_shown_as_before()
    {
        var diffs = IndexModel.DiffOf(Change("TaskReport", """{"OwnerUsername":"jane.doe"}"""));

        Assert.Equal("jane.doe", diffs.Single(d => d.Field == "Owner").After);
    }

    [Fact]
    public void Fields_use_form_names_and_rich_text_is_flagged()
    {
        var diffs = IndexModel.DiffOf(Change("TaskReport",
            """{"Title":"Datacenter Utilization","ContentHtml":"<p>x</p>","IsPublished":false}"""));

        Assert.Equal(DiffKind.Html, diffs.Single(d => d.Field == "Details").Kind);
        Assert.Equal("No", diffs.Single(d => d.Field == "Published").After);
        Assert.Equal("Title", diffs[0].Field);   // the form's order: title first
    }
}
