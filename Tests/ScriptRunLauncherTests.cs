using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;

namespace Tests;

public class ScriptRunLauncherTests
{
    [Theory]
    [InlineData("powershell")]
    [InlineData("cmd")]
    public void BuildRunBat_flag_off_is_unchanged(string language)
    {
        var s = new Script { Title = "t", Language = language, Code = "Write-Host 'hi'", RunAsAdmin = false };
        var bat = ApiEndpoints.BuildRunBat(s);

        Assert.DoesNotContain("net session", bat);
        Assert.DoesNotContain("RunAs", bat);
        Assert.StartsWith("@echo off\r\n", bat);
    }

    [Theory]
    [InlineData("powershell")]
    [InlineData("cmd")]
    public void BuildRunBat_flag_on_adds_elevation_prologue(string language)
    {
        var s = new Script { Title = "t", Language = language, Code = "Write-Host 'hi'", RunAsAdmin = true };
        var bat = ApiEndpoints.BuildRunBat(s);

        Assert.Contains("net session >nul 2>&1", bat);
        Assert.Contains("Start-Process -FilePath '%~f0' -Verb RunAs", bat);
        Assert.Contains("exit /b", bat);
        Assert.Contains("cd /d \"%~dp0\"", bat);
    }
}
