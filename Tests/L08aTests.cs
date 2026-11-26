using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using Xunit;

namespace Tests;

public class L08aTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65536)]
    public void Validate_rejects_port_out_of_range(int port)
    {
        var problems = SettingsModel.ValidateEmailSettings(new AppSetting { SmtpPort = port });

        Assert.Contains(problems, p => p.Field == "SmtpPort");
    }

    [Fact]
    public void Validate_rejects_bad_from_and_recipient()
    {
        var problems = SettingsModel.ValidateEmailSettings(new AppSetting
        {
            SmtpPort = 25, FromAddress = "nope", Recipients = "a@b.com, bad@"
        });

        Assert.Contains(problems, p => p.Field == "FromAddress");
        Assert.Contains(problems, p => p.Field == "Recipients");
    }

    [Fact]
    public void Validate_accepts_good_and_blank_values()
    {
        Assert.Empty(SettingsModel.ValidateEmailSettings(new AppSetting
        {
            SmtpPort = 587, FromAddress = "kb@x.com", Recipients = "a@b.com; c@d.org"
        }));
        Assert.Empty(SettingsModel.ValidateEmailSettings(new AppSetting { SmtpPort = 25, FromAddress = "", Recipients = "" }));
    }
}
