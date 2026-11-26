using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Mvc;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel
{
    public List<MentorAssignment> MentorAssignments { get; set; } = new();

    [BindProperty] public string? AssignNewcomer { get; set; }
    [BindProperty] public string? AssignMentor { get; set; }

    public async Task<IActionResult> OnPostAssignMentorAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        try
        {
            await _mentors.AssignAsync(AssignNewcomer ?? "", AssignMentor ?? "");
            TempData["Msg"] = "Mentor assigned.";
        }
        catch (InvalidOperationException ex) { TempData["Err"] = ex.Message; }
        return RedirectToPage(new { tab = "Users" });
    }

    public async Task<IActionResult> OnPostUnassignMentorAsync(int id)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        await _mentors.UnassignAsync(id);
        TempData["Msg"] = "Mentor assignment removed.";
        return RedirectToPage(new { tab = "Users" });
    }
}
