using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.GetStarted;

/// <summary>A mentor's view of their assigned newcomers' roadmap progress, with the handover
/// confirmation at 100%. Admins see every pairing. Nobody else may open it.</summary>
public class MenteesModel : PageModel
{
    private readonly MentorService _mentors;
    public MenteesModel(MentorService mentors) => _mentors = mentors;

    public List<MenteeProgress> Mentees { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_mentors.CanMentor) return RedirectToPage("/AccessDenied");
        Mentees = await _mentors.MenteesAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(int id)
    {
        if (!_mentors.CanMentor) return RedirectToPage("/AccessDenied");
        try
        {
            await _mentors.ConfirmHandoverAsync(id);
            TempData["Msg"] = "Handover confirmed.";
        }
        catch (InvalidOperationException ex) { TempData["Err"] = ex.Message; }
        return RedirectToPage();
    }
}
