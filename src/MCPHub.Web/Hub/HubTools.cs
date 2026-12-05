namespace MCPHub.Web.Hub;

/// <summary>
/// The hub's management tools by their exposed names. The console calls nothing else; whether each is
/// available is the hub's decision (its feature switches, and the signed-in user's grants).
/// </summary>
public static class HubTools
{
    // mcphub__ — operate managed servers (MCPHUB_AGENT_MANAGEMENT_*).
    public const string ListServices = "mcphub__list_services";
    public const string Start = "mcphub__start";
    public const string Stop = "mcphub__stop";
    public const string Restart = "mcphub__restart";
    public const string Install = "mcphub__install";
    public const string Update = "mcphub__update";
    public const string CheckServiceUpdates = "mcphub__check_service_updates";
    public const string CheckHubUpdate = "mcphub__check_hub_update";

    // users__ — identity (MCPHUB_ADMINISTRATION_ENABLED).
    public const string UsersList = "users__list";
    public const string UsersCreate = "users__create";
    public const string UsersRotateKey = "users__rotate_key";
    public const string UsersRename = "users__rename";
    public const string UsersSetEnabled = "users__set_enabled";
    public const string UsersDelete = "users__delete";

    // permissions__ — grants (MCPHUB_ADMINISTRATION_ENABLED).
    public const string PermissionsStatus = "permissions__status";
    public const string PermissionsListGrants = "permissions__list_grants";
    public const string PermissionsExplain = "permissions__explain";
    public const string PermissionsSetGrants = "permissions__set_grants";
    public const string PermissionsClearGrants = "permissions__clear_grants";
    public const string PermissionsSetAllowUnauthenticated = "permissions__set_allow_unauthenticated";

    // recipes__ — the knowledge base as agents see it (MCPHUB_RECIPES_*).
    public const string RecipesList = "recipes__list";

    // hub__ — everything else the desktop's pages do. Only for the admin key and users granted hub__ by name.
    public const string Services = "hub__services";
    public const string ServiceAction = "hub__service_action";
    public const string SetAutoStart = "hub__set_auto_start";
    public const string ReadConfig = "hub__read_config";
    public const string WriteConfig = "hub__write_config";
    public const string Logs = "hub__logs";
    public const string ReadLog = "hub__read_log";
    public const string ClearLog = "hub__clear_log";
    public const string Proxy = "hub__proxy";
    public const string RefreshUpstream = "hub__refresh_upstream";
    public const string SaveUserServer = "hub__save_user_server";
    public const string RemoveUserServer = "hub__remove_user_server";
    public const string Diagnostics = "hub__diagnostics";
    public const string Recipes = "hub__recipes";
    public const string SaveRecipe = "hub__save_recipe";
    public const string DeleteRecipe = "hub__delete_recipe";
    public const string Router = "hub__router";
    public const string RouterListener = "hub__router_listener";
    public const string RouterSaveOutput = "hub__router_save_output";
    public const string RouterRemoveOutput = "hub__router_remove_output";
    public const string RouterTestOutput = "hub__router_test_output";
    public const string RouterSetDefault = "hub__router_set_default";
    public const string RouterSetRoute = "hub__router_set_route";
    public const string RouterRemoveRoute = "hub__router_remove_route";
    public const string Settings = "hub__settings";
    public const string SetSettings = "hub__set_settings";
    public const string BackupCategories = "hub__backup_categories";
    public const string BackupExport = "hub__backup_export";
    public const string BackupInspect = "hub__backup_inspect";
    public const string BackupImport = "hub__backup_import";

    /// <summary>The namespace prefix of a tool name, e.g. <c>kodi</c> for <c>kodi__play</c>.</summary>
    public static string ServerKey(string tool)
    {
        var separator = tool.IndexOf("__", StringComparison.Ordinal);
        return separator > 0 ? tool[..separator] : tool;
    }
}
