using MCPHub.Core.Catalog;
using Xunit;

namespace MCPHub.Tests;

/// <summary>
/// The Config menu entries for RemoteAdmin follow the inventory paths its main configuration names
/// (GitHub issue #12), rather than fixed file names.
/// </summary>
public class ServiceConfigLocatorTests : IDisposable
{
    private const string Windows = "remote_admin_windows_servers.json";
    private const string Linux = "remote_admin_linux_servers.json";

    private static readonly Func<string, string?> NoEnvironment = _ => null;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcphub-locate-" + Guid.NewGuid().ToString("N"));
    private readonly string _install;
    private readonly ServiceCatalogEntry _entry = ServiceCatalog.FindByName("RemoteAdminMCPSharp")!;

    public ServiceConfigLocatorTests()
    {
        _install = Path.Combine(_root, "servers");
        Directory.CreateDirectory(_install);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private void WriteMain(string json, string name = "RemoteAdminMCPSharp.json")
        => File.WriteAllText(Path.Combine(_install, name), json);

    private ConfigFileLocation Locate(string fileName, Func<string, string?>? environment = null)
        => ServiceConfigLocator.Locate(_entry, _install, fileName, environment ?? NoEnvironment)!;

    private static string Inventories(string? windows, string? linux) =>
        $$"""{ "RemoteAdmin": { "WindowsInventoryPath": {{Json(windows)}}, "LinuxInventoryPath": {{Json(linux)}} } }""";

    private static string Json(string? value) =>
        value is null ? "null" : System.Text.Json.JsonSerializer.Serialize(value);

    [Fact]
    public void The_shipped_defaults_resolve_inside_the_install_folder()
    {
        WriteMain(Inventories(Windows, Linux));

        Assert.Equal(Path.Combine(_install, Windows), Locate(Windows).Path);
        Assert.Equal(Path.Combine(_install, Linux), Locate(Linux).Path);
    }

    [Fact]
    public void An_omitted_setting_uses_the_documented_default()
    {
        WriteMain("""{ "RemoteAdmin": { "ReadOnly": true } }""");

        var location = Locate(Windows);

        Assert.Equal(Path.Combine(_install, Windows), location.Path);
        Assert.Null(location.Problem);
    }

    [Fact]
    public void A_null_setting_uses_the_documented_default_like_the_binder()
    {
        WriteMain(Inventories(null, null));

        Assert.Equal(Path.Combine(_install, Linux), Locate(Linux).Path);
    }

    [Fact]
    public void A_renamed_file_is_followed()
    {
        WriteMain(Inventories("prod-windows.json", Linux));

        var location = Locate(Windows);

        Assert.Equal(Path.Combine(_install, "prod-windows.json"), location.Path);
        Assert.Contains("RemoteAdmin:WindowsInventoryPath", location.Source);
    }

    [Fact]
    public void A_relative_subdirectory_resolves_against_the_install_folder()
    {
        WriteMain(Inventories(Path.Combine("inventory", "win.json"), Linux));

        Assert.Equal(Path.Combine(_install, "inventory", "win.json"), Locate(Windows).Path);
    }

    [Fact]
    public void An_absolute_path_outside_the_install_folder_is_used_as_is()
    {
        var elsewhere = Path.Combine(_root, "shared", "linux.json");
        WriteMain(Inventories(Windows, elsewhere));

        Assert.Equal(elsewhere, Locate(Linux).Path);
    }

    [Fact]
    public void The_local_override_wins_over_the_main_file()
    {
        WriteMain(Inventories("main.json", Linux));
        WriteMain("""{ "remoteadmin": { "windowsinventorypath": "local.json" } }""", "RemoteAdminMCPSharp.Local.json");

        Assert.Equal(Path.Combine(_install, "local.json"), Locate(Windows).Path);
    }

    [Fact]
    public void The_prefixed_environment_variable_wins_over_every_file()
    {
        WriteMain(Inventories("main.json", Linux));
        var env = new Dictionary<string, string?>
        {
            ["RemoteAdmin__WindowsInventoryPath"] = "plain.json",
            ["REMOTEADMINMCP_RemoteAdmin__WindowsInventoryPath"] = "prefixed.json",
        };

        var location = Locate(Windows, k => env.GetValueOrDefault(k));

        Assert.Equal(Path.Combine(_install, "prefixed.json"), location.Path);
        Assert.Contains("REMOTEADMINMCP_RemoteAdmin__WindowsInventoryPath", location.Source);
    }

    [Fact]
    public void A_change_made_after_a_first_lookup_is_seen_on_the_next()
    {
        WriteMain(Inventories(Windows, Linux));
        Assert.Equal(Path.Combine(_install, Windows), Locate(Windows).Path);

        WriteMain(Inventories("moved.json", Linux));

        Assert.Equal(Path.Combine(_install, "moved.json"), Locate(Windows).Path);
    }

    [Fact]
    public void A_missing_main_configuration_is_reported_not_guessed()
    {
        var location = Locate(Windows);

        Assert.Null(location.Path);
        Assert.Contains("RemoteAdminMCPSharp.json", location.Problem);
    }

    [Fact]
    public void A_malformed_main_configuration_is_reported_not_guessed()
    {
        WriteMain("""{ "RemoteAdmin": { "WindowsInventoryPath": """);

        var location = Locate(Windows);

        Assert.Null(location.Path);
        Assert.Contains("not valid JSON", location.Problem);
    }

    [Fact]
    public void A_setting_of_the_wrong_type_is_reported()
    {
        WriteMain("""{ "RemoteAdmin": { "WindowsInventoryPath": 42 } }""");

        Assert.Contains("not a file path", Locate(Windows).Problem);
    }

    [Fact]
    public void An_empty_setting_is_reported()
    {
        WriteMain(Inventories("", Linux));

        Assert.Contains("is empty", Locate(Windows).Problem);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_accepted_like_the_server_accepts_them()
    {
        WriteMain("""
            {
              // where the hosts are
              "RemoteAdmin": { "WindowsInventoryPath": "commented.json", },
            }
            """);

        Assert.Equal(Path.Combine(_install, "commented.json"), Locate(Windows).Path);
    }

    [Fact]
    public void The_primary_entry_is_always_the_main_configuration()
    {
        var all = ServiceConfigLocator.Locate(_entry, _install, NoEnvironment);

        Assert.True(all[0].IsPrimary);
        Assert.Equal(Path.Combine(_install, "RemoteAdminMCPSharp.json"), all[0].Path);
        Assert.Equal([Windows, Linux], all.Skip(1).Select(l => l.FileName));
    }

    // ---- opening (ConfigFileResolver over a located file) ----

    [Fact]
    public void Opening_a_renamed_file_that_does_not_exist_copies_the_shipped_template_to_it()
    {
        WriteMain(Inventories("renamed.json", Linux));
        var template = Path.Combine(_install, "remote_admin_windows_servers.example.json");
        File.WriteAllText(template, "{\"template\":true}");

        var result = ConfigFileResolver.Resolve(Locate(Windows), _install);

        Assert.Equal(ConfigFileOutcome.CreatedFromExample, result.Outcome);
        Assert.Equal(Path.Combine(_install, "renamed.json"), result.Path);
        Assert.Equal("{\"template\":true}", File.ReadAllText(result.Path!));
        Assert.True(File.Exists(template), "the shipped template stays for other uses");
        Assert.False(File.Exists(Path.Combine(_install, Windows)), "the default-named file is not created");
    }

    [Fact]
    public void Opening_the_default_file_still_promotes_its_template_in_place()
    {
        WriteMain(Inventories(Windows, Linux));
        File.WriteAllText(Path.Combine(_install, "remote_admin_linux_servers.example.json"), "{}");

        var result = ConfigFileResolver.Resolve(Locate(Linux), _install);

        Assert.Equal(ConfigFileOutcome.CreatedFromExample, result.Outcome);
        Assert.Equal(Path.Combine(_install, Linux), result.Path);
    }

    [Fact]
    public void Opening_a_file_in_a_new_subdirectory_creates_the_directory()
    {
        WriteMain(Inventories(Path.Combine("inventory", "win.json"), Linux));
        File.WriteAllText(Path.Combine(_install, "remote_admin_windows_servers.example.json"), "{}");

        var result = ConfigFileResolver.Resolve(Locate(Windows), _install);

        Assert.True(File.Exists(Path.Combine(_install, "inventory", "win.json")));
        Assert.Equal(ConfigFileOutcome.CreatedFromExample, result.Outcome);
    }

    [Fact]
    public void Opening_an_existing_file_outside_the_install_folder_opens_it()
    {
        var elsewhere = Path.Combine(_root, "shared", "linux.json");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        File.WriteAllText(elsewhere, "{\"real\":true}");
        WriteMain(Inventories(Windows, elsewhere));

        var result = ConfigFileResolver.Resolve(Locate(Linux), _install);

        Assert.Equal(ConfigFileOutcome.Existing, result.Outcome);
        Assert.Equal(elsewhere, result.Path);
    }

    [Fact]
    public void A_missing_file_with_no_template_is_reported_and_nothing_else_is_opened()
    {
        WriteMain(Inventories("renamed.json", Linux));
        File.WriteAllText(Path.Combine(_install, Windows), "{\"unused\":true}");

        var result = ConfigFileResolver.Resolve(Locate(Windows), _install);

        Assert.False(result.Exists);
        Assert.Null(result.Path);
        Assert.Contains("renamed.json", result.Problem);
    }

    [Fact]
    public void An_unreadable_main_configuration_opens_nothing()
    {
        WriteMain("not json");
        File.WriteAllText(Path.Combine(_install, Windows), "{}");

        var result = ConfigFileResolver.Resolve(Locate(Windows), _install);

        Assert.False(result.Exists);
        Assert.Contains("not valid JSON", result.Problem);
    }
}
