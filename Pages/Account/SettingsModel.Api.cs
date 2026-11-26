using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel
{
    public async Task<IActionResult> OnPostCreateApiKeyAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var name = string.IsNullOrWhiteSpace(NewApiKeyName) ? $"Key {DateTime.Now:yyyy-MM-dd}" : NewApiKeyName!.Trim();
        if (name.Length > 80) name = name[..80];
        var key = System.Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        _db.ApiKeys.Add(new ApiKey { Name = name, KeyHash = ApiKey.Hash(key), CreatedBy = _user.Name });

        var s = await _db.Settings.FindAsync(1) ?? new AppSetting();
        s.ApiEnabled = true;
        if (_db.Entry(s).State == EntityState.Detached) _db.Settings.Add(s);
        await _db.SaveChangesAsync();

        TempData["NewApiKey"] = key;
        TempData["Msg"] = $"API key '{name}' created and the API is enabled. Copy the key now — it isn't shown again.";
        return RedirectToPage(new { tab = "Integrations" });
    }

    public async Task<IActionResult> OnPostRevokeApiKeyAsync(int id)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var k = await _db.ApiKeys.FindAsync(id);
        if (k is not null) { k.Revoked = true; await _db.SaveChangesAsync(); TempData["Msg"] = $"API key '{k.Name}' revoked."; }
        return RedirectToPage(new { tab = "Integrations" });
    }

    public async Task<IActionResult> OnPostDisableApiAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var s = await _db.Settings.FindAsync(1);
        if (s is not null) { s.ApiEnabled = false; s.ApiWriteEnabled = false; await _db.SaveChangesAsync(); }
        TempData["Msg"] = "The API is now disabled.";
        return RedirectToPage(new { tab = "Integrations" });
    }

    public async Task<IActionResult> OnPostSaveApiModeAsync(bool apiWrite)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var s = await _db.Settings.FindAsync(1);
        if (s is not null) { s.ApiWriteEnabled = apiWrite; await _db.SaveChangesAsync(); }
        TempData["Msg"] = apiWrite
            ? "API access mode set to READ & WRITE — key holders can now create, edit and delete content."
            : "API access mode set to read-only.";
        return RedirectToPage(new { tab = "Integrations" });
    }
}
