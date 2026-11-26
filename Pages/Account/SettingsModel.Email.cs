using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel
{
    public async Task<IActionResult> OnPostSaveSettingsAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var problems = ValidateEmailSettings(SettingsInput);
        if (problems.Count > 0)
        {
            foreach (var (field, message) in problems) ModelState.AddModelError("SettingsInput." + field, message);
            TempData["Err"] = string.Join(" ", problems.Select(p => p.Message));
            Tab = "Integrations";
            await LoadAsync();
            return Page();
        }
        var s = await _db.Settings.FindAsync(1) ?? new AppSetting();
        s.NotificationsEnabled = SettingsInput.NotificationsEnabled;
        s.NotifyOnCreate = SettingsInput.NotifyOnCreate;
        s.NotifyOnEdit = SettingsInput.NotifyOnEdit;
        s.Recipients = SettingsInput.Recipients?.Trim() ?? "";
        s.SmtpHostInternal = SettingsInput.SmtpHostInternal?.Trim() ?? "";
        s.SmtpPort = SettingsInput.SmtpPort;
        s.FromAddress = SettingsInput.FromAddress?.Trim() ?? "";
        if (_db.Entry(s).State == EntityState.Detached) _db.Settings.Add(s);
        await _db.SaveChangesAsync();
        TempData["Msg"] = "Email & SMTP settings saved.";
        return RedirectToPage(new { tab = "Integrations" });
    }

    /// <summary>Field-level problems with the email settings form: port outside 1-65535, a malformed
    /// From address, or a malformed entry in the comma/semicolon-separated Recipients. Blank addresses are allowed.</summary>
    public static List<(string Field, string Message)> ValidateEmailSettings(AppSetting input)
    {
        var problems = new List<(string, string)>();
        if (input.SmtpPort < 1 || input.SmtpPort > 65535)
            problems.Add((nameof(AppSetting.SmtpPort), "Port must be between 1 and 65535."));
        var from = input.FromAddress?.Trim();
        if (!string.IsNullOrEmpty(from) && !IsAddress(from))
            problems.Add((nameof(AppSetting.FromAddress), "From address is not a valid email address."));
        var bad = (input.Recipients ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(r => !IsAddress(r)).ToList();
        if (bad.Count > 0)
            problems.Add((nameof(AppSetting.Recipients), "Not a valid email address: " + string.Join(", ", bad) + "."));
        return problems;
    }

    private static bool IsAddress(string value) =>
        System.Net.Mail.MailAddress.TryCreate(value, out var a) && a.Address == value;

    public async Task<IActionResult> OnPostTestEmailAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var (ok, err) = await _email.SendTestAsync(string.IsNullOrWhiteSpace(TestEmailTo) ? null : TestEmailTo);
        TempData[ok ? "Msg" : "Err"] = ok ? "Test email sent." : "Test email failed: " + err;
        return RedirectToPage(new { tab = "Integrations" });
    }
}
