using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

public class L08bTests
{
    [Fact]
    public void Describe_includes_inner_exception_message()
    {
        var ex = new InvalidOperationException("Failure sending mail.", new IOException("Connection refused"));

        var text = EmailService.Describe(ex);

        Assert.Contains("Failure sending mail.", text);
        Assert.Contains("Connection refused", text);
    }
}
