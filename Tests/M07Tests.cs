using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

public class M07Tests
{
    [Theory]
    [InlineData("bullet")]
    [InlineData("ordered")]
    public void Sanitize_keeps_data_list_attribute(string kind)
    {
        var html = $"<ol><li data-list=\"{kind}\">item</li></ol>";

        var result = new HtmlSanitizerService().Sanitize(html);

        Assert.Contains($"data-list=\"{kind}\"", result);
    }
}
