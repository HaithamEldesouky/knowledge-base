using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Manages a user's personal named lists (collections of KB items).</summary>
public class ListService
{
    private readonly AppDbContext _db;
    public ListService(AppDbContext db) => _db = db;

    public static readonly string[] Types = ContentTypes.All;
    private static string UrlFor(string type, int id) => ContentTypes.DetailsUrl(type, id);

    public Task<List<UserList>> GetListsAsync(string username, CancellationToken ct = default)
        => _db.UserLists.Where(l => l.Username == username)
            .Include(l => l.Items).OrderBy(l => l.Name).ToListAsync(ct);

    /// <summary>Resolve a list's items to titles/urls, dropping any the user can no longer see.</summary>
    public async Task<List<ListItemView>> ResolveItemsAsync(UserList list, CancellationToken ct = default)
    {
        var result = new List<ListItemView>();
        foreach (var group in list.Items.GroupBy(i => i.ItemType))
        {
            var ids = group.Select(i => i.ItemId).Distinct().ToList();
            var titles = await _db.ResolveTitlesAsync(group.Key, ids, ct: ct);
            foreach (var i in group)
                if (titles.TryGetValue(i.ItemId, out var title))
                    result.Add(new ListItemView(i.Id, i.ItemType, i.ItemId, title, UrlFor(i.ItemType, i.ItemId)));
        }
        return result.OrderBy(r => r.Type).ThenBy(r => r.Title).ToList();
    }

    /// <summary>The user's lists, each flagged whether it already contains (type,id).</summary>
    public async Task<List<UserListSummary>> SummariesForItemAsync(string username, string? type, int? id, CancellationToken ct = default)
    {
        var lists = await _db.UserLists.Where(l => l.Username == username)
            .Include(l => l.Items).OrderBy(l => l.Name).ToListAsync(ct);
        return lists.Select(l => new UserListSummary(l.Id, l.Name, l.Items.Count,
            type != null && id != null && l.Items.Any(i => i.ItemType == type && i.ItemId == id))).ToList();
    }

    public async Task<UserList> CreateAsync(string username, string name, CancellationToken ct = default)
    {
        var list = new UserList { Username = username, Name = name.Trim() };
        _db.UserLists.Add(list);
        await _db.SaveChangesAsync(ct);
        return list;
    }

    private Task<UserList?> OwnedAsync(int listId, string username, CancellationToken ct)
        => _db.UserLists.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == listId && l.Username == username, ct);

    public async Task<bool> AddAsync(int listId, string username, string type, int id, CancellationToken ct = default)
    {
        if (!Types.Contains(type)) return false;
        var list = await OwnedAsync(listId, username, ct);
        if (list is null) return false;
        if (list.Items.Any(i => i.ItemType == type && i.ItemId == id)) return true; // already there
        _db.UserListItems.Add(new UserListItem { ListId = listId, ItemType = type, ItemId = id });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RemoveAsync(int listId, string username, string type, int id, CancellationToken ct = default)
    {
        var list = await OwnedAsync(listId, username, ct);
        var item = list?.Items.FirstOrDefault(i => i.ItemType == type && i.ItemId == id);
        if (item is not null) { _db.UserListItems.Remove(item); await _db.SaveChangesAsync(ct); }
    }

    public async Task DeleteListAsync(int listId, string username, CancellationToken ct = default)
    {
        var list = await _db.UserLists.FirstOrDefaultAsync(l => l.Id == listId && l.Username == username, ct);
        if (list is not null) { _db.UserLists.Remove(list); await _db.SaveChangesAsync(ct); }
    }
}
