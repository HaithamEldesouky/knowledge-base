using System.ComponentModel.DataAnnotations;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.TagHelpers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Tests;

/// <summary>The mandatory fields of the four content types: Title, Category (where the type has one),
/// Short summary and the Details body are refused when empty and carry the red * on the form.</summary>
public class MandatoryFieldTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private static bool Flags(object model, string member) =>
        Validate(model).Any(r => r.MemberNames.Contains(member));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("<p><br></p>", false)]
    [InlineData("<p>&nbsp;</p>", false)]
    [InlineData("<p>Steps</p>", true)]
    [InlineData("<p><img src=\"/media/a.png\"></p>", true)]
    [InlineData("<table><tr><td></td></tr></table>", true)]
    [InlineData("plain text", true)]
    public void HasContent_ignores_empty_markup(string? html, bool expected) =>
        Assert.Equal(expected, MandatoryAttribute.HasContent(html));

    [Fact]
    public void Solution_needs_title_category_summary_and_details()
    {
        var s = new Solution { Title = "", Category = "", Summary = " ", ContentHtml = "<p><br></p>" };
        foreach (var f in new[] { "Title", "Category", "Summary", "ContentHtml" }) Assert.True(Flags(s, f), f);

        s = new Solution { Title = "T", Category = "C", Summary = "S", ContentHtml = "<p>Body</p>" };
        Assert.Empty(Validate(s));
    }

    [Fact]
    public void TaskReport_needs_title_category_summary_and_details()
    {
        var r = new TaskReport { Title = "T", Category = "C", OwnerUsername = "N/A" };
        Assert.True(Flags(r, "Summary"));
        Assert.True(Flags(r, "ContentHtml"));

        r.Summary = "S"; r.ContentHtml = "<p>Body</p>";
        Assert.Empty(Validate(r));
    }

    [Fact]
    public void Project_needs_name_summary_and_how_to_use_but_not_build_docs()
    {
        var p = new Project { Name = "P", OwnerUsername = "N/A" };
        Assert.True(Flags(p, "Summary"));
        Assert.True(Flags(p, "HowToUseHtml"));
        Assert.False(Flags(p, "BuildDocsHtml"));

        p.Summary = "S"; p.HowToUseHtml = "<p>Use it</p>";
        Assert.Empty(Validate(p));
    }

    [Fact]
    public void Script_needs_title_description_language_and_code()
    {
        var s = new Script { Title = "T", Language = "powershell", Code = "" };
        Assert.True(Flags(s, "Description"));
        Assert.True(Flags(s, "Code"));

        s.Description = "D"; s.Code = "Get-Date";
        Assert.Empty(Validate(s));
    }

    [Fact]
    public void Optional_fields_stay_optional()
    {
        var s = new Solution { Title = "T", Category = "C", Summary = "S", ContentHtml = "<p>B</p>", Tags = null, ThumbnailUrl = null, ProjectId = null };
        Assert.Empty(Validate(s));
    }

    [Fact]
    public void Every_required_message_reads_the_same_way()
    {
        var messages = Validate(new Solution()).Concat(Validate(new Script { Language = "" })).Concat(Validate(new TaskReport()))
            .Concat(Validate(new Project())).Select(r => r.ErrorMessage!).ToList();

        Assert.NotEmpty(messages);
        Assert.All(messages, m => Assert.Matches(@"^[A-Z][^.]* is required\.$", m));
        Assert.Contains("Category is required.", messages);
    }

    private static string RenderLabel(Type model, string property)
    {
        var provider = new EmptyModelMetadataProvider();
        var meta = provider.GetMetadataForProperty(model, property);
        var helper = new RequiredMarkTagHelper { For = new ModelExpression(property, new ModelExplorer(provider, meta, null)) };
        var output = new TagHelperOutput("label", new TagHelperAttributeList(), (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        helper.Process(new TagHelperContext(new TagHelperAttributeList(), new Dictionary<object, object>(), "id"), output);
        return output.PostContent.GetContent();
    }

    [Theory]
    [InlineData(typeof(Solution), "Title", true)]      // [Required]
    [InlineData(typeof(Solution), "Summary", true)]    // [Mandatory]
    [InlineData(typeof(Solution), "Tags", false)]
    [InlineData(typeof(Solution), "ThumbnailUrl", false)]
    [InlineData(typeof(Script), "Code", true)]
    [InlineData(typeof(Project), "BuildDocsHtml", false)]
    public void Label_gets_a_red_star_only_for_mandatory_fields(Type model, string property, bool starred) =>
        Assert.Equal(starred, RenderLabel(model, property).Contains("kb-required"));
}
