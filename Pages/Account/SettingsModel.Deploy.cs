using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel
{
    [BindProperty] public string? UpdatePathInput { get; set; }

    public async Task<IActionResult> OnPostSaveUpdatePathAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var path = string.IsNullOrWhiteSpace(UpdatePathInput) ? "dist" : UpdatePathInput.Trim();

        var s = await _db.Settings.FindAsync(1) ?? new AppSetting();
        s.UpdatePath = path;
        if (_db.Entry(s).State == EntityState.Detached) _db.Settings.Add(s);
        await _db.SaveChangesAsync();

        DatabaseStartup.SyncUpdatePathFile(_db, _env.ContentRootPath);

        TempData["Msg"] = "Update path saved.";
        return RedirectToPage(new { tab = "System" });
    }
}
