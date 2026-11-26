using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;

namespace ITKnowledgeBase.Pages.Account;

// The Permissions tab: who approves changes on each dashboard card (ADR 0007), and the
// review period behind the Audit page.
public partial class SettingsModel
{
    /// <summary>Cards that name a single Approver: card → username. A card missing here is "Any admin".</summary>
    public Dictionary<string, string> CardApprovers { get; set; } = new();

    /// <summary>A card's name as the dashboard shows it.</summary>
    public static string CardLabel(string card) => card switch
    {
        "Project" => "Projects",
        "Solution" => "Solutions",
        "Script" => "Scripts",
        "TaskReport" => "Tasks and Reports",
        "Request" => "Queue",
        _ => card
    };

    public async Task<IActionResult> OnPostCardApproverAsync(string card, string? approver,
        [FromServices] ApprovalService approvals)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        try
        {
            await approvals.SetApproverAsync(card, approver);
            TempData["Msg"] = string.IsNullOrWhiteSpace(approver)
                ? $"{CardLabel(card)}: any admin approves."
                : $"{CardLabel(card)}: {approver} is now the only approver.";
        }
        catch (InvalidOperationException ex) { TempData["Err"] = ex.Message; }
        return RedirectToPage(new { tab = "Permissions" });
    }

    /// <summary>The Review period card: how long an item may go untouched before the Audit page lists it.</summary>
    public async Task<IActionResult> OnPostReviewPeriodAsync(int months, [FromServices] ReviewService reviews)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        try
        {
            await reviews.SetPeriodAsync(months);
            TempData["Msg"] = $"Review period set to {months} month(s).";
        }
        catch (InvalidOperationException ex) { TempData["Err"] = ex.Message; }
        return RedirectToPage(new { tab = "Permissions" });
    }
}
