using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.Lists;

public class IndexModel : PageModel
{
    private readonly ListService _lists;
    private readonly IUserContext _user;
    public IndexModel(ListService lists, IUserContext user) { _lists = lists; _user = user; }

    public record ListView(int Id, string Name, List<ListItemView> Items);
    public List<ListView> Lists { get; set; } = new();

    [BindProperty] public string? NewListName { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var lists = await _lists.GetListsAsync(_user.Username);
        Lists = new();
        foreach (var l in lists)
            Lists.Add(new ListView(l.Id, l.Name, await _lists.ResolveItemsAsync(l)));
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        if (!string.IsNullOrWhiteSpace(NewListName))
            await _lists.CreateAsync(_user.Username, NewListName!);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteListAsync(int id)
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        await _lists.DeleteListAsync(id, _user.Username);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRemoveItemAsync(int id, string type, int itemId)
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        await _lists.RemoveAsync(id, _user.Username, type, itemId);
        return RedirectToPage();
    }
}
