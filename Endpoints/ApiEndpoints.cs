namespace ITKnowledgeBase.Endpoints;

/// <summary>Internal browser API, one partial per feature: ApiEndpoints.{Files,Cards,Suggest,Comments,Links,Notifications,Collections,Backup,Update}.cs.</summary>
public static partial class ApiEndpoints
{
    public static void MapKbApi(this WebApplication app, bool requireLogin)
    {
        MapFiles(app, requireLogin);
        MapCards(app, requireLogin);
        MapSuggest(app, requireLogin);
        MapComments(app, requireLogin);
        MapLinks(app, requireLogin);
        MapNotifications(app, requireLogin);
        MapCollections(app, requireLogin);
        MapTransfer(app, requireLogin);
        MapBackup(app);
        MapUpdate(app);
    }
}
