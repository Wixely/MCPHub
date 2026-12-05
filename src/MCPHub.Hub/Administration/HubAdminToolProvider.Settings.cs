using System.Text.Json;
using MCPHub.Core.Administration;
using MCPHub.Core.Backup;
using MCPHub.Core.Infrastructure;
using MCPHub.Core.Management;
using MCPHub.Core.Models;
using MCPHub.Core.Permissions;
using MCPHub.Core.Recipes;
using MCPHub.Core.Routing;
using MCPHub.Core.Services;
using MCPHub.Core.Settings;
using MCPHub.Core.Users;
using MCPHub.Hub.Proxy;
using ModelContextProtocol.Protocol;

namespace MCPHub.Hub.Administration;

public sealed partial class HubAdminToolProvider
{
    // ---- recipes --------------------------------------------------------------------------------

    private CallToolResult Recipes(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<IRecipeStore>();
        var query = OptionalText(arguments, "query");
        var recipes = string.IsNullOrWhiteSpace(query) ? store.All : store.Search(query);
        return Json(new HubRecipes
        {
            FilePath = store.FilePath,
            Total = store.All.Count,
            Recipes = [.. recipes],
        }, HubAdminJsonContext.Default.HubRecipes);
    }

    private CallToolResult SaveRecipe(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<IRecipeStore>();
        var draft = new RecipeDraft
        {
            Title = OptionalText(arguments, "title"),
            When = OptionalText(arguments, "when"),
            Then = OptionalText(arguments, "then"),
            Services = OptionalStrings(arguments, "services") ?? [],
            Notes = OptionalText(arguments, "notes"),
        };

        var id = OptionalText(arguments, "id");
        // A recipe deleted while it was being edited is saved as a new one rather than lost.
        var saved = (string.IsNullOrWhiteSpace(id) ? null : store.Update(id, draft, RecipeSources.User))
                    ?? store.Add(draft, RecipeSources.User);
        return Json(saved, HubAdminJsonContext.Default.Recipe);
    }

    private CallToolResult DeleteRecipe(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var id = Text(arguments, "id");
        return Get<IRecipeStore>().Remove(id)
            ? Done($"Recipe {id} was removed.")
            : throw new HubAdminException("hub.no_such_recipe", $"No recipe has the id '{id}'.");
    }

    // ---- router ---------------------------------------------------------------------------------

    private CallToolResult Router()
    {
        var store = Get<RouterStore>();
        var host = Get<RouterHost>();
        var activity = Get<IRouterActivityLog>();
        var users = Get<IUserDirectory>().Snapshot.Users;
        var config = store.Snapshot;

        return Json(new HubRouterStatus
        {
            LoadError = store.LoadError,
            Running = host.IsRunning,
            EndpointUrl = host.EndpointUrl,
            BindAddress = host.BindAddress,
            ConfiguredBindAddress = host.ConfiguredBindAddress,
            Port = host.IsRunning ? host.Port : config.Port,
            ConfiguredPort = config.Port,
            StartOnLaunch = config.StartOnLaunch,
            LastError = host.LastError,
            ListenerPin = Get<IHubDeployment>().PinFor(DeploymentSettings.RouterListener),
            DefaultOutputId = config.DefaultOutputId,
            LastRejection = (activity as RouterActivityLog)?.LastRejection,
            Warning = Get<IPermissionsConfigurationSource>().Snapshot.AllowUnauthenticated
                ? "Callers without a key are let into the proxy, but the Router always needs one: only the users routed here can use it."
                : null,
            Outputs = [.. config.Outputs.Select(Describe)],
            Routes = [.. config.Inputs.Select(input =>
            {
                var user = users.FirstOrDefault(u => string.Equals(u.Id, input.UserId, StringComparison.Ordinal));
                var seen = activity.Get(input.UserId);
                return new HubRouterRoute
                {
                    UserId = input.UserId,
                    UserName = user?.Name,
                    UserExists = user is not null,
                    UserEnabled = user?.Enabled ?? false,
                    OutputId = input.OutputId,
                    LastConnected = seen.RequestCount > 0 ? seen.LastConnected : null,
                    RequestCount = seen.RequestCount,
                };
            })],
        }, HubAdminJsonContext.Default.HubRouterStatus);
    }

    private static HubRouterOutput Describe(RouterOutput output) => new()
    {
        Id = output.Id,
        Name = output.Name,
        BaseUrl = output.BaseUrl,
        Model = output.Model,
        HasKey = !string.IsNullOrEmpty(output.ProtectedApiKey),
    };

    private async Task<CallToolResult> RouterListenerAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var store = Get<RouterStore>();
        var host = Get<RouterHost>();
        var action = Text(arguments, "action");
        switch (action)
        {
            case "start":
                await host.StartAsync(cancellationToken: cancellationToken);
                return Done($"The Router is listening on {host.EndpointUrl}.");

            case "stop":
                await host.StopAsync();
                return Done("The Router is stopped.");

            case "apply":
            {
                if (Get<IHubDeployment>().PinFor(DeploymentSettings.RouterListener) is { } pin)
                {
                    throw new HubAdminException("hub.pinned",
                        $"Where the Router listens is decided by the deployment ({pin.Source}).",
                        "Change it in the container's environment and recreate the container.");
                }

                var config = store.Snapshot;
                var bind = OptionalText(arguments, "bind_address")?.Trim() is { Length: > 0 } b ? b : config.BindAddress;
                var port = OptionalInt(arguments, "port") ?? config.Port;
                var startOnLaunch = OptionalBool(arguments, "start_on_launch") ?? config.StartOnLaunch;
                RouterConfigurationRules.ParseBindAddress(bind);

                var rebound = await host.ApplyListenerAsync(() => store.Configure(bind, port, startOnLaunch), cancellationToken);
                return Done(rebound
                    ? $"The Router moved to {host.EndpointUrl}."
                    : host.IsRunning ? "Saved. The Router was already listening there." : $"Saved. The Router will listen on {bind}:{port} when it starts.");
            }

            default:
                throw new HubAdminException("hub.bad_argument", "'action' must be start, stop or apply.");
        }
    }

    private CallToolResult RouterSaveOutput(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<RouterStore>();
        var id = OptionalText(arguments, "id");
        // Null keeps the stored key; an empty string clears it — the store's own convention.
        var apiKey = OptionalBool(arguments, "clear_key") == true
            ? string.Empty
            : OptionalText(arguments, "api_key") is { Length: > 0 } key ? key : null;
        var model = OptionalText(arguments, "model");
        var savedId = store.SaveOutput(
            string.IsNullOrWhiteSpace(id) ? null : id,
            Text(arguments, "name").Trim(),
            Text(arguments, "base_url").Trim(),
            string.IsNullOrWhiteSpace(model) ? null : model.Trim(),
            apiKey);
        var saved = store.Snapshot.Outputs.First(o => string.Equals(o.Id, savedId, StringComparison.Ordinal));
        return Json(Describe(saved), HubAdminJsonContext.Default.HubRouterOutput);
    }

    private CallToolResult RouterRemoveOutput(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var id = Text(arguments, "id");
        var store = Get<RouterStore>();
        var output = FindOutput(store, id);
        store.RemoveOutput(id);
        return Done($"Output '{output.Name}' was removed.");
    }

    private async Task<CallToolResult> RouterTestOutputAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var output = FindOutput(Get<RouterStore>(), Text(arguments, "id"));
        var result = await Get<IRouterOutputTester>().TestAsync(output, cancellationToken);
        return Json(new HubRouterTest
        {
            OutputId = output.Id,
            Succeeded = result.Succeeded,
            Summary = result.Summary,
            ElapsedMilliseconds = Math.Round(result.Elapsed.TotalMilliseconds),
            ModelCount = result.ModelCount,
        }, HubAdminJsonContext.Default.HubRouterTest);
    }

    private CallToolResult RouterSetDefault(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<RouterStore>();
        var id = OptionalText(arguments, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            store.SetDefault(null);
            return Done("There is no default output now: users without an output of their own are refused.");
        }

        var output = FindOutput(store, id);
        store.SetDefault(id);
        return Done($"Users without an output of their own now go to '{output.Name}'.");
    }

    private CallToolResult RouterSetRoute(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<RouterStore>();
        var user = FindUser(Text(arguments, "user"));
        var output = OptionalText(arguments, "output");
        store.SetRoute(user.Id, string.IsNullOrWhiteSpace(output) ? null : FindOutput(store, output).Id);
        return Done(string.IsNullOrWhiteSpace(output)
            ? $"'{user.Name}' may use the Router, through the default output."
            : $"'{user.Name}' may use the Router, through '{FindOutput(store, output).Name}'.");
    }

    private CallToolResult RouterRemoveRoute(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var userId = Text(arguments, "user");
        Get<RouterStore>().RemoveRoute(userId);
        Get<IRouterActivityLog>().Forget(userId);
        return Done("That user can no longer use the Router.");
    }

    private static RouterOutput FindOutput(RouterStore store, string id) =>
        store.Snapshot.Outputs.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.Ordinal))
        ?? throw new HubAdminException("hub.no_such_output", $"No output has the id '{id}'.", "See hub__router.");

    private HubUser FindUser(string id) =>
        Get<IUserDirectory>().Snapshot.Users.FirstOrDefault(u => string.Equals(u.Id, id, StringComparison.Ordinal))
        ?? throw new HubAdminException("hub.no_such_user", $"No user has the id '{id}'.", "See users__list.");

    // ---- settings -------------------------------------------------------------------------------

    /// <summary>The switches, in the order a settings page shows them.</summary>
    private IReadOnlyList<(HubSwitch Switch, Action<MCPHubSettings, bool> Set)> Switches()
    {
        var settings = Get<ISettingsStore>().Current;
        var administration = Get<AdministrationPolicy>();
        var management = Get<AgentManagementPolicy>();
        var recipes = Get<RecipeAccessPolicy>();
        var deployment = Get<IHubDeployment>();

        return
        [
            (new HubSwitch
            {
                Name = "administration",
                Label = "Let users manage this hub",
                Description = "Offers users__, permissions__ and hub__ tools to users granted them. The admin key has them regardless.",
                Value = administration.AdministrationEnabled,
                Stored = settings.AdministrationEnabled,
                PinnedBy = administration.OverrideSource ?? deployment.PinFor(DeploymentSettings.Administration)?.Source,
            }, (s, v) => s.AdministrationEnabled = v),
            (new HubSwitch
            {
                Name = "agent_management",
                Label = "Let agents manage servers",
                Description = "Offers the mcphub__ tools: list servers, plus whichever of the three below are on.",
                Value = management.ManagementEnabled,
                Stored = settings.AgentManagementEnabled,
                PinnedBy = management.ManagementEnabledOverrideSource,
            }, (s, v) => s.AgentManagementEnabled = v),
            (new HubSwitch
            {
                Name = "agent_management_control",
                Label = "Start, stop and restart",
                Description = "mcphub__start, mcphub__stop, mcphub__restart.",
                Value = management.ControlSwitch,
                Stored = settings.AgentManagementControlEnabled,
                PinnedBy = management.ControlOverrideSource,
            }, (s, v) => s.AgentManagementControlEnabled = v),
            (new HubSwitch
            {
                Name = "agent_management_install",
                Label = "Install and update",
                Description = "mcphub__install, mcphub__update.",
                Value = management.InstallSwitch,
                Stored = settings.AgentManagementInstallEnabled,
                PinnedBy = management.InstallOverrideSource,
            }, (s, v) => s.AgentManagementInstallEnabled = v),
            (new HubSwitch
            {
                Name = "agent_management_update_checks",
                Label = "Check GitHub for releases",
                Description = "mcphub__check_service_updates, mcphub__check_hub_update.",
                Value = management.UpdateChecksSwitch,
                Stored = settings.AgentManagementUpdateChecksEnabled,
                PinnedBy = management.UpdateChecksOverrideSource,
            }, (s, v) => s.AgentManagementUpdateChecksEnabled = v),
            (new HubSwitch
            {
                Name = "recipes",
                Label = "Let agents use recipes",
                Description = "Offers recipes__list and recipes__get.",
                Value = recipes.RecipesEnabled,
                Stored = settings.RecipesEnabled,
                PinnedBy = recipes.RecipesEnabledOverrideSource,
            }, (s, v) => s.RecipesEnabled = v),
            (new HubSwitch
            {
                Name = "recipes_agent_edit",
                Label = "Let agents add and edit recipes",
                Description = "Offers recipes__add, recipes__update and recipes__remove.",
                Value = recipes.AgentEditSwitch,
                Stored = settings.RecipesAgentEditEnabled,
                PinnedBy = recipes.AgentEditOverrideSource,
            }, (s, v) => s.RecipesAgentEditEnabled = v),
        ];
    }

    private CallToolResult Settings()
    {
        var settings = Get<ISettingsStore>().Current;
        var deployment = Get<IHubDeployment>();
        return Json(new HubSettingsView
        {
            Head = deployment.Head,
            SharedServersFolder = settings.SharedServersFolder,
            EffectiveServersFolder = Get<IServiceManager>().ServersFolder,
            Flavor = settings.Flavor,
            AutoCheckForHubUpdates = settings.AutoCheckForHubUpdates,
            GithubTokenStored = Get<ISecretStore>().Has(SecretKeys.GithubPat),
            Switches = [.. Switches().Select(s => s.Switch)],
            Pins = [.. deployment.Pins],
        }, HubAdminJsonContext.Default.HubSettingsView);
    }

    private async Task<CallToolResult> SetSettingsAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var store = Get<ISettingsStore>();
        var settings = store.Current;
        var changes = new List<string>();

        // Everything is checked before anything is written, so a refused switch does not leave the
        // other half of the request applied.
        var switches = Switches();
        var requested = new List<(Action<MCPHubSettings, bool> Set, bool Value, string Label)>();
        if (arguments is not null && arguments.TryGetValue("switches", out var map) && map.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in map.EnumerateObject())
            {
                var (description, set) = switches.FirstOrDefault(s => s.Switch.Name == property.Name);
                if (description is null)
                    throw new HubAdminException("hub.bad_argument", $"There is no switch called '{property.Name}'.", "See hub__settings.");
                if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new HubAdminException("hub.bad_argument", $"'{property.Name}' must be true or false.");
                var value = property.Value.GetBoolean();
                if (description.PinnedBy is { } pinned && value != description.Value)
                    throw new HubAdminException("hub.pinned", $"'{description.Label}' is decided by the deployment ({pinned}).",
                        "Change it in the environment MCPHub runs with.");
                requested.Add((set, value, description.Label));
            }
        }

        var flavor = OptionalText(arguments, "flavor") is { } f
            ? Enum.TryParse<PublishFlavor>(f, ignoreCase: true, out var parsed)
                ? parsed
                : throw new HubAdminException("hub.bad_argument", "'flavor' must be SelfContained or FrameworkDependent.")
            : (PublishFlavor?)null;

        foreach (var (set, value, label) in requested)
        {
            set(settings, value);
            changes.Add($"{label}: {(value ? "on" : "off")}");
        }

        if (OptionalText(arguments, "shared_servers_folder") is { } folder)
        {
            var next = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
            if (!string.Equals(next, settings.SharedServersFolder, StringComparison.Ordinal))
            {
                settings.SharedServersFolder = next;
                changes.Add("servers folder (takes effect when MCPHub restarts)");
            }
        }

        if (flavor is { } chosen)
        {
            settings.Flavor = chosen;
            Get<IServiceManager>().Flavor = chosen;
            changes.Add($"downloads: {chosen}");
        }

        if (OptionalBool(arguments, "auto_check_hub_updates") is { } autoCheck)
        {
            settings.AutoCheckForHubUpdates = autoCheck;
            changes.Add($"automatic update checks: {(autoCheck ? "on" : "off")}");
        }

        var secrets = Get<ISecretStore>();
        if (OptionalBool(arguments, "clear_github_token") == true)
        {
            secrets.Set(SecretKeys.GithubPat, null);
            changes.Add("GitHub token cleared");
        }
        else if (OptionalText(arguments, "github_token") is { Length: > 0 } token)
        {
            secrets.Set(SecretKeys.GithubPat, token.Trim());
            changes.Add("GitHub token stored");
        }

        await store.SaveAsync(cancellationToken);
        return Done(changes.Count == 0 ? "Nothing changed." : "Saved: " + string.Join("; ", changes) + ".");
    }

    // ---- backup ---------------------------------------------------------------------------------

    private static readonly IReadOnlyDictionary<SettingsCategory, (string Label, string Description, bool Default)> CategoryText =
        new Dictionary<SettingsCategory, (string, string, bool)>
        {
            [SettingsCategory.General] = ("General and proxy",
                "Servers folder, download flavour, auto-started servers, and the proxy's address. A container keeps its own address.", true),
            [SettingsCategory.UserServers] = ("User-added MCP servers",
                "The servers added on the Proxy page. Their tokens travel only with Tokens and keys.", true),
            [SettingsCategory.Users] = ("Users",
                "Who may use this hub, with each one's key hash so existing keys keep working. Merged: local users are kept.", true),
            [SettingsCategory.Permissions] = ("Permissions",
                "What each user may use, whether callers without a key get in, and the administration switch. Merged by user.", true),
            [SettingsCategory.Router] = ("Model Router routes",
                "Listener, outputs and routes. Take Users with it. Upstream keys travel only with Tokens and keys.", true),
            [SettingsCategory.Recipes] = ("Recipes",
                "The recipes knowledge base. Merged by id: local recipes are kept.", true),
            [SettingsCategory.AgentAndEngine] = ("Agent and engine",
                "DaggerAgent and Slopworks folders, auto-start choices, and the agent-management and recipe switches.", true),
            [SettingsCategory.Appearance] = ("Appearance",
                "The desktop's theme and window size. Nothing in a container uses it.", false),
            [SettingsCategory.Secrets] = ("Tokens and keys",
                "GitHub token, MCP server tokens and Router upstream keys. Needs a password.", false),
        };

    private CallToolResult BackupCategories() => Json(new HubBackupCategories
    {
        Categories = [.. Get<ISettingsArchiveService>().Categories.Select(c =>
        {
            var (label, description, @default) = CategoryText.TryGetValue(c, out var text) ? text : (c.ToString(), string.Empty, false);
            return new HubBackupCategory(c, label, description, @default, c == SettingsCategory.Secrets);
        })],
    }, HubAdminJsonContext.Default.HubBackupCategories);

    private static List<SettingsCategory> ReadCategories(IReadOnlyDictionary<string, JsonElement>? arguments) =>
        [.. (OptionalStrings(arguments, "categories") ?? throw new HubAdminException("hub.bad_argument", "'categories' is required."))
            .Select(name => Enum.TryParse<SettingsCategory>(name, ignoreCase: true, out var category)
                ? category
                : throw new HubAdminException("hub.bad_argument", $"'{name}' is not a settings category.", "See hub__backup_categories."))];

    private static byte[] ReadArchive(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        try
        {
            return Convert.FromBase64String(Text(arguments, "archive"));
        }
        catch (FormatException)
        {
            throw new HubAdminException("hub.bad_argument", "'archive' is not base64.");
        }
    }

    private CallToolResult BackupExport(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var categories = ReadCategories(arguments);
        var password = OptionalText(arguments, "password");
        var archive = Get<ISettingsArchiveService>().Export(categories, password);
        return Json(new HubBackupArchive
        {
            FileName = $"mcphub-settings-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            ContentBase64 = Convert.ToBase64String(archive),
            Bytes = archive.Length,
            Categories = [.. Get<ISettingsArchiveService>().Categories.Where(categories.Contains)],
            Encrypted = !string.IsNullOrEmpty(password),
        }, HubAdminJsonContext.Default.HubBackupArchive);
    }

    private CallToolResult BackupInspect(IReadOnlyDictionary<string, JsonElement>? arguments) =>
        Json(Get<ISettingsArchiveService>().Inspect(ReadArchive(arguments)), HubAdminJsonContext.Default.SettingsArchiveManifest);

    private async Task<CallToolResult> BackupImportAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var archive = ReadArchive(arguments);
        var categories = ReadCategories(arguments);
        var password = OptionalText(arguments, "password");

        var store = Get<ISettingsStore>();
        var coordinator = Get<ProxyCoordinator>();
        var proxyBefore = (store.Current.ProxyBindAddress, store.Current.ProxyPort);

        var result = await Get<ISettingsArchiveService>().ImportAsync(archive, categories, password, cancellationToken);

        // The archive may have come from a desktop with its own ports and switches. What the deployment
        // decides goes back on before anything acts on the imported values.
        var deployment = Get<IHubDeployment>();
        deployment.Reapply();
        await store.SaveAsync(cancellationToken);

        var touched = new Dictionary<string, SettingsCategory[]>
        {
            [DeploymentSettings.ProxyListener] = [SettingsCategory.General],
            [DeploymentSettings.RouterListener] = [SettingsCategory.Router],
            [DeploymentSettings.Administration] = [SettingsCategory.Permissions],
        };
        var kept = deployment.Pins
            .Where(p => touched.TryGetValue(p.Setting, out var by) && by.Any(result.Applied.Contains))
            .Select(p => $"{p.Setting}: {p.Value} ({p.Source})")
            .ToArray();

        Get<IServiceManager>().Flavor = store.Current.Flavor;
        var restart = result.RequiresRestartFor.ToList();
        if (deployment.PinFor(DeploymentSettings.RouterListener) is not null)
            restart.RemoveAll(r => r.StartsWith("router listener", StringComparison.Ordinal));
        if (result.Applied.Contains(SettingsCategory.General)
            && (store.Current.ProxyBindAddress, store.Current.ProxyPort) != proxyBefore)
            restart.Add("the proxy's address (it keeps its current one until MCPHub restarts)");

        if (result.Applied.Any(c => c is SettingsCategory.UserServers or SettingsCategory.Secrets))
            await coordinator.RefreshUserServersAsync();

        return Json(new HubBackupImport
        {
            Applied = [.. result.Applied],
            Notes = [.. result.Notes],
            RequiresRestartFor = [.. restart],
            KeptFromDeployment = kept,
        }, HubAdminJsonContext.Default.HubBackupImport);
    }
}
