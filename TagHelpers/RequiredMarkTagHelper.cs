using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using ITKnowledgeBase.Models;
using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.TagHelpers;

/// <summary>
/// Adds the red * to every <c>&lt;label asp-for&gt;</c> whose property is mandatory — it carries
/// <c>[Required]</c> or <see cref="MandatoryAttribute"/> — so a form never has to repeat the marker by hand.
/// Runs after the built-in label helper has written the text.
/// </summary>
[HtmlTargetElement("label", Attributes = "asp-for")]
public class RequiredMarkTagHelper : TagHelper
{
    public override int Order => 10;

    [HtmlAttributeName("asp-for")]
    public ModelExpression? For { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var meta = For?.Metadata;
        if (meta is null) return;
        var attrs = meta.ContainerType?.GetProperty(meta.PropertyName ?? "")?.GetCustomAttributes(true);
        if (attrs is null || !attrs.Any(a => a is RequiredAttribute or MandatoryAttribute)) return;
        output.PostContent.AppendHtml(" <span class=\"kb-required\" title=\"Required\" aria-hidden=\"true\">*</span>");
    }
}
