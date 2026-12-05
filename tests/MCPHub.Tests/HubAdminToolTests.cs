using MCPHub.Core.Administration;
using MCPHub.Core.Backup;
using MCPHub.Core.Infrastructure;
using MCPHub.Core.Logging;
using MCPHub.Core.Permissions;
using MCPHub.Core.Services;
using MCPHub.Core.Settings;
using MCPHub.Core.Users;
using MCPHub.Hosting;
using MCPHub.Hub;
using MCPHub.Web.Hub;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using FakeAppPaths = MCPHub.Tests.RecipeStoreTests.FakeAppPaths;
using TempDir = MCPHub.Tests.RecipeStoreTests.TempDir;

namespace MCPHub.Tests;

/// <summary>
/// The hub__ tools behind the web console: who gets them, and that each does what its desktop page
/// does. Run through a fully composed hub on a real listener, with the console's own client.
/// </summary>
public sealed class HubAdminToolTests : IAsyncLifetime
{
    private const string AdminKeyValue = "admin-key-for-hub-admin-tests-0123";

    private readonly TempDir _directory = new();
    private readonly PinnedDeployment _deployment = new();
    private ServiceProvider _provider = default!;
    private ProxyHost _host = default!;
    private Uri _endpoint = default!;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(new FakeAppPaths(_directory.Path));
        services.AddSingleton(AdminKey.FromEnvironment(name => name == AdminKey.Variable ? AdminKeyValue : null));
        HubComposition.ConfigureHub(services);
        _deployment.Settings = () => _provider.GetRequiredService<ISettingsStore>();
        services.AddSingleton<IHubDeployment>(_deployment);
        _provider = services.BuildServiceProvider();

        _host = _provider.GetRequiredService<ProxyHost>();
        await _host.StartAsync("127.0.0.1", 0);
        _endpoint = new Uri(_host.EndpointUrl);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        await _provider.DisposeAsync();
        _directory.Dispose();
    }

    private Task<HubClient> ConnectAsync(string? key = AdminKeyValue) =>
        HubClient.ConnectAsync(_endpoint, key, NullLoggerFactory.Instance);

    private T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    /// <summary>A user with these grants, administration on, and unauthenticated callers still let in.</summary>
    private string CreateUser(params string[] grants)
    {
        Get<ISettingsStore>().Current.AdministrationEnabled = true;
        var (user, key) = Get<UserStore>().Create("someone");
        Get<PermissionsStore>().SetGrants(user.Id, grants);
        return key;
    }

    // ---- who gets them ----

    [Fact]
    public async Task The_admin_key_gets_every_hub_tool()
    {
        await using var admin = await ConnectAsync();

        foreach (var tool in typeof(HubTools).GetFields().Select(f => (string)f.GetRawConstantValue()!).Where(t => t.StartsWith("hub__", StringComparison.Ordinal)))
            Assert.True(admin.Has(tool), tool);
    }

    [Fact]
    public async Task Granting_everything_does_not_reach_the_hub_tools()
    {
        var key = CreateUser("*");
        await using var client = await ConnectAsync(key);

        Assert.True(client.Has(HubTools.UsersList));
        Assert.DoesNotContain(client.Tools, t => t.Name.StartsWith("hub__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_user_granted_hub_tools_by_name_gets_them()
    {
        var key = CreateUser(HubAdmin.WholeGrant);
        await using var client = await ConnectAsync(key);

        Assert.True(client.Has(HubTools.ReadConfig));
        Assert.All(client.Tools, t => Assert.StartsWith("hub__", t.Name));
    }

    [Fact]
    public async Task A_single_hub_tool_can_be_granted_on_its_own()
    {
        var key = CreateUser(HubTools.Logs);
        await using var client = await ConnectAsync(key);

        Assert.Equal([HubTools.Logs], client.Tools.Select(t => t.Name));
    }

    [Fact]
    public async Task Hub_tools_also_need_the_administration_switch()
    {
        var key = CreateUser(HubAdmin.WholeGrant);
        Get<ISettingsStore>().Current.AdministrationEnabled = false;
        await using var client = await ConnectAsync(key);

        Assert.Empty(client.Tools);
    }

    [Fact]
    public async Task Callers_without_a_key_never_get_hub_tools()
    {
        Get<ISettingsStore>().Current.AdministrationEnabled = true;
        Assert.True(Get<PermissionsStore>().Snapshot.AllowUnauthenticated);
        await using var anonymous = await ConnectAsync(key: null);

        Assert.True(anonymous.Has(HubTools.UsersList));
        Assert.DoesNotContain(anonymous.Tools, t => t.Name.StartsWith("hub__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Explain_names_the_explicit_grant_rule()
    {
        CreateUser("*");
        var user = Get<UserStore>().Snapshot.Users.Single();
        await using var admin = await ConnectAsync();

        var explanation = await admin.CallAsync<PermissionsExplanation>(HubTools.PermissionsExplain, new { user = user.Id, tool = HubTools.ReadConfig });

        Assert.False(explanation.Available);
        Assert.Contains(explanation.Denials, d => d.Code == HubAdministrationPolicy.ExplicitGrantCode);
    }

    // ---- services and configuration files ----

    [Fact]
    public async Task A_config_file_is_written_read_back_and_protected_from_a_stale_write()
    {
        await using var admin = await ConnectAsync();
        var service = (await admin.CallAsync<HubServiceList>(HubTools.Services)).Services[0];
        var primary = Assert.Single(service.ConfigFiles, f => f.IsPrimary);
        Assert.False(primary.Exists);

        await admin.CallAsync<HubConfigSaved>(HubTools.WriteConfig, new { service = service.Name, content = """{ "A": 1 }""" });
        var read = await admin.CallAsync<HubConfigContent>(HubTools.ReadConfig, new { service = service.Name });
        Assert.Equal("""{ "A": 1 }""", read.Content);

        // Someone else changes it meanwhile.
        await File.WriteAllTextAsync(read.Path, """{ "A": 2 }""");
        var stale = await Assert.ThrowsAsync<HubToolException>(() => admin.CallAsync<HubConfigSaved>(HubTools.WriteConfig,
            new { service = service.Name, content = """{ "A": 3 }""", expected_version = read.Version }));
        Assert.Equal("hub.config_changed", stale.Code);
        Assert.Equal("""{ "A": 2 }""", await File.ReadAllTextAsync(read.Path));
    }

    [Fact]
    public async Task Invalid_json_is_refused_and_a_valid_edit_keeps_a_backup_of_the_previous_file()
    {
        await using var admin = await ConnectAsync();
        var name = (await admin.CallAsync<HubServiceList>(HubTools.Services)).Services[0].Name;
        await admin.CallAsync<HubConfigSaved>(HubTools.WriteConfig, new { service = name, content = "{ \"First\": true }" });

        var invalid = await Assert.ThrowsAsync<HubToolException>(() => admin.CallAsync<HubConfigSaved>(HubTools.WriteConfig,
            new { service = name, content = "{ \"Broken\": " }));
        Assert.Equal("hub.config_invalid", invalid.Code);

        // Comments are allowed, as the services' own configuration loader allows them.
        var saved = await admin.CallAsync<HubConfigSaved>(HubTools.WriteConfig,
            new { service = name, content = "// note\n{ \"Second\": true, }" });
        Assert.NotNull(saved.BackupFolder);
        var backedUp = Directory.GetFiles(saved.BackupFolder!, "*.json", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(ServiceConfigBackup.ManifestFileName, StringComparison.Ordinal));
        Assert.Contains(backedUp, f => File.ReadAllText(f).Contains("First", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Auto_start_is_stored_by_service_name()
    {
        await using var admin = await ConnectAsync();
        var service = (await admin.CallAsync<HubServiceList>(HubTools.Services)).Services[0];

        await admin.CallAsync<HubAdminChange>(HubTools.SetAutoStart, new { service = service.Key, enabled = true });

        Assert.Contains(service.Name, Get<ISettingsStore>().Current.AutoStartServices);
        Assert.True((await admin.CallAsync<HubServiceList>(HubTools.Services)).Services[0].AutoStart);
    }

    // ---- logs ----

    [Fact]
    public async Task Logs_are_listed_read_filtered_and_cleared()
    {
        var logs = Get<ILogStore>();
        logs.Append("Example", new LogLine(DateTimeOffset.Now, LogStream.Stdout, "starting up"));
        logs.Append("Example", new LogLine(DateTimeOffset.Now, LogStream.Stderr, "it broke"));
        await using var admin = await ConnectAsync();

        Assert.Contains((await admin.CallAsync<HubLogSources>(HubTools.Logs)).Sources, s => s is { Name: "Example", Lines: 2 });
        var filtered = await admin.CallAsync<HubLog>(HubTools.ReadLog, new { source = "Example", contains = "BROKE" });
        Assert.Equal(2, filtered.Total);
        Assert.Equal("it broke", Assert.Single(filtered.Lines).Text);

        await admin.CallAsync<HubAdminChange>(HubTools.ClearLog, new { source = "Example" });
        Assert.Empty(logs.Snapshot("Example"));
    }

    // ---- proxy ----

    [Fact]
    public async Task An_added_server_keeps_its_token_out_of_settings()
    {
        await using var admin = await ConnectAsync();

        var added = await admin.CallAsync<HubUserServer>(HubTools.SaveUserServer, new
        {
            name = "Elsewhere", kind = "http", endpoint = "http://127.0.0.1:9/mcp", auth = "bearer", token = "secret-token",
        });

        Assert.True(added.HasToken);
        Assert.Equal("secret-token", Get<ISecretStore>().Get(SecretKeys.UserServerToken(added.Id)));
        var proxy = await admin.CallAsync<HubProxyStatus>(HubTools.Proxy);
        Assert.Contains(proxy.UserServers, s => s.Id == added.Id && s.HasToken);

        var refused = await Assert.ThrowsAsync<HubToolException>(() => admin.CallAsync<HubUserServer>(HubTools.SaveUserServer,
            new { id = added.Id, kind = "stdio" }));
        Assert.Equal("hub.bad_argument", refused.Code);

        await admin.CallAsync<HubAdminChange>(HubTools.RemoveUserServer, new { id = added.Id });
        Assert.Empty(Get<ISettingsStore>().Current.UserServers);
        Assert.Null(Get<ISecretStore>().Get(SecretKeys.UserServerToken(added.Id)));
    }

    [Fact]
    public async Task Diagnostics_list_the_hubs_own_tools_whatever_anyone_is_granted()
    {
        await using var admin = await ConnectAsync();

        var diagnostics = await admin.CallAsync<HubDiagnostics>(HubTools.Diagnostics);

        Assert.True(diagnostics.ProxyRunning);
        Assert.Contains(diagnostics.Groups, g => g.Key == HubAdmin.ProviderKey && g.Tools.Any(t => t.ExposedName == HubTools.ReadConfig));
        Assert.Contains(diagnostics.Groups, g => g.Key == "mcphub");
    }

    // ---- recipes ----

    [Fact]
    public async Task Recipes_saved_here_are_the_users_and_are_saved_even_with_agent_edits_off()
    {
        Get<ISettingsStore>().Current.RecipesAgentEditEnabled = false;
        await using var admin = await ConnectAsync();

        var recipe = await admin.CallAsync<Core.Recipes.Recipe>(HubTools.SaveRecipe,
            new { title = "Start it first", when = "kodi tools are missing", then = "start kodi", services = new[] { "kodi" } });
        Assert.Equal(Core.Recipes.RecipeSources.User, recipe.Source);

        await admin.CallAsync<Core.Recipes.Recipe>(HubTools.SaveRecipe,
            new { id = recipe.Id, title = "Start kodi first", when = recipe.When, then = recipe.Then });
        Assert.Equal("Start kodi first", Assert.Single((await admin.CallAsync<HubRecipes>(HubTools.Recipes)).Recipes).Title);

        await admin.CallAsync<HubAdminChange>(HubTools.DeleteRecipe, new { id = recipe.Id });
        Assert.Empty(Get<Core.Recipes.IRecipeStore>().All);
    }

    // ---- router ----

    [Fact]
    public async Task Router_outputs_and_routes_are_managed_and_keys_never_come_back()
    {
        var (user, _) = Get<UserStore>().Create("agent");
        await using var admin = await ConnectAsync();

        var output = await admin.CallAsync<HubRouterOutput>(HubTools.RouterSaveOutput,
            new { name = "Local", base_url = "http://127.0.0.1:9/v1", api_key = "upstream-secret" });
        Assert.True(output.HasKey);
        await admin.CallAsync<HubAdminChange>(HubTools.RouterSetDefault, new { id = output.Id });
        await admin.CallAsync<HubAdminChange>(HubTools.RouterSetRoute, new { user = user.Id });

        var router = await admin.CallAsync<HubRouterStatus>(HubTools.Router);
        Assert.Equal(output.Id, router.DefaultOutputId);
        Assert.Contains(router.Routes, r => r.UserId == user.Id && r.UserName == "agent" && r.OutputId is null);
        Assert.DoesNotContain("upstream-secret", await admin.CallTextAsync(HubTools.Router));

        var cleared = await admin.CallAsync<HubRouterOutput>(HubTools.RouterSaveOutput,
            new { id = output.Id, name = "Local", base_url = "http://127.0.0.1:9/v1", clear_key = true });
        Assert.False(cleared.HasKey);

        await admin.CallAsync<HubAdminChange>(HubTools.RouterRemoveRoute, new { user = user.Id });
        Assert.Empty((await admin.CallAsync<HubRouterStatus>(HubTools.Router)).Routes);
    }

    [Fact]
    public async Task A_listener_the_deployment_decides_cannot_be_moved()
    {
        _deployment.PinRouter = true;
        await using var admin = await ConnectAsync();

        var refused = await Assert.ThrowsAsync<HubToolException>(() =>
            admin.CallAsync<HubAdminChange>(HubTools.RouterListener, new { action = "apply", port = 6001 }));

        Assert.Equal("hub.pinned", refused.Code);
        Assert.NotNull((await admin.CallAsync<HubRouterStatus>(HubTools.Router)).ListenerPin);
    }

    // ---- settings ----

    [Fact]
    public async Task Settings_change_and_a_pinned_switch_is_refused_whole()
    {
        _deployment.PinAdministration = false;
        _deployment.Reapply();
        await using var admin = await ConnectAsync();

        var settings = await admin.CallAsync<HubSettingsView>(HubTools.Settings);
        Assert.Equal("container", settings.Head);
        Assert.NotNull(Assert.Single(settings.Switches, s => s.Name == "administration").PinnedBy);

        var refused = await Assert.ThrowsAsync<HubToolException>(() => admin.CallAsync<HubAdminChange>(HubTools.SetSettings,
            new { switches = new Dictionary<string, bool> { ["recipes"] = false, ["administration"] = true } }));
        Assert.Equal("hub.pinned", refused.Code);
        // Nothing of the refused request was applied.
        Assert.True(Get<ISettingsStore>().Current.RecipesEnabled);

        await admin.CallAsync<HubAdminChange>(HubTools.SetSettings,
            new { switches = new Dictionary<string, bool> { ["recipes"] = false }, github_token = "ghp_example", flavor = "FrameworkDependent" });
        Assert.False(Get<ISettingsStore>().Current.RecipesEnabled);
        Assert.Equal("ghp_example", Get<ISecretStore>().Get(SecretKeys.GithubPat));
        Assert.Equal(Core.Models.PublishFlavor.FrameworkDependent, Get<IServiceManager>().Flavor);
    }

    // ---- backup ----

    [Fact]
    public async Task An_archive_round_trips_through_the_console_and_the_deployment_keeps_its_listener()
    {
        var (alice, _) = Get<UserStore>().Create("alice");
        Get<PermissionsStore>().SetGrants(alice.Id, [HubAdmin.WholeGrant]);
        await using var admin = await ConnectAsync();

        var categories = await admin.CallAsync<HubBackupCategories>(HubTools.BackupCategories);
        Assert.Contains(categories.Categories, c => c.Category == SettingsCategory.Permissions && c.Default);

        var exported = await admin.CallAsync<HubBackupArchive>(HubTools.BackupExport,
            new { categories = new[] { "General", "Users", "Permissions" } });
        Assert.EndsWith(".zip", exported.FileName);

        var manifest = await admin.CallAsync<SettingsArchiveManifest>(HubTools.BackupInspect, new { archive = exported.ContentBase64 });
        Assert.Equal([SettingsCategory.General, SettingsCategory.Users, SettingsCategory.Permissions], manifest.Categories);

        // The live hub drifts after the export: alice is gone, and the archive was taken from a desktop-ish port.
        Get<PermissionsStore>().SetGrants(alice.Id, []);
        _deployment.PinProxy = true;

        var imported = await admin.CallAsync<HubBackupImport>(HubTools.BackupImport,
            new { archive = exported.ContentBase64, categories = new[] { "General", "Users", "Permissions" } });

        Assert.Equal([HubAdmin.WholeGrant], Get<PermissionsStore>().GrantsFor(alice.Id)!.Tools);
        Assert.Equal(PinnedDeployment.ProxyPort, Get<ISettingsStore>().Current.ProxyPort);
        Assert.Contains(imported.KeptFromDeployment, k => k.StartsWith(DeploymentSettings.ProxyListener, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_archive_with_secrets_needs_a_password()
    {
        await using var admin = await ConnectAsync();

        var refused = await Assert.ThrowsAsync<HubToolException>(() =>
            admin.CallAsync<HubBackupArchive>(HubTools.BackupExport, new { categories = new[] { "Secrets" } }));

        Assert.Equal("hub.archive", refused.Code);
    }

    /// <summary>A container's pins, switched on per test.</summary>
    private sealed class PinnedDeployment : IHubDeployment
    {
        public const int ProxyPort = 5899;

        public Func<ISettingsStore> Settings { get; set; } = default!;
        public bool PinProxy { get; set; }
        public bool PinRouter { get; set; }
        public bool? PinAdministration { get; set; }

        public string Head => "container";

        public IReadOnlyList<DeploymentPin> Pins =>
        [
            .. PinProxy ? [new DeploymentPin(DeploymentSettings.ProxyListener, $"0.0.0.0:{ProxyPort}", "MCPHUB_PROXY_PORT")] : Array.Empty<DeploymentPin>(),
            .. PinRouter ? [new DeploymentPin(DeploymentSettings.RouterListener, "0.0.0.0:5801", "MCPHUB_ROUTER_PORT")] : Array.Empty<DeploymentPin>(),
            .. PinAdministration is { } a ? [new DeploymentPin(DeploymentSettings.Administration, a ? "on" : "off", "MCPHUB_ADMINISTRATION_ENABLED")] : Array.Empty<DeploymentPin>(),
        ];

        public void Reapply()
        {
            if (PinProxy)
                Settings().Current.ProxyPort = ProxyPort;
            if (PinAdministration is { } administration)
                Settings().Current.AdministrationEnabled = administration;
        }
    }
}
