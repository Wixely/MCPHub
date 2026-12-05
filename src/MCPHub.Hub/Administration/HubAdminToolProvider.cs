using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MCPHub.Core.Administration;
using MCPHub.Core.Models;
using MCPHub.Core.Services;
using MCPHub.Proxy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace MCPHub.Hub.Administration;

/// <summary>
/// Everything the desktop's pages do, as <c>hub__*</c> tools, so a hub without a window — a container —
/// can be run from a web console: services and their configuration files, logs, the proxy and the
/// servers added to it, diagnostics, recipes, the Model Router, settings, and settings archives.
///
/// <para>Who may call these is <see cref="HubAdministrationPolicy"/>'s decision (the admin key, or a
/// user granted them by name — never <c>*</c>) stacked with the administration switch. This class only
/// does the work.</para>
///
/// <para>What it leaves out is what would cut the console off from the hub it is talking to: there is
/// no tool to stop the proxy or move it to another port. Those are the deployment's (a container's
/// environment) or the desktop's Settings page.</para>
/// </summary>
public sealed partial class HubAdminToolProvider : ILocalToolProvider
{
    private const string ServiceArgument = """
        "service": { "type": "string", "description": "Which server: its name, key or display name. See hub__services." }
        """;

    private const string NoArguments = """{ "type": "object", "properties": {} }""";

    private static readonly IReadOnlyList<Tool> ToolDefinitions =
    [
        // ---- services ----
        Define("services", "Every server MCPHub manages: install and run state, versions, auto-start, and its configuration files.", NoArguments),
        Define("service_action", "Start, stop, restart, install or update a server, or check GitHub for newer releases (of one server, every server, or MCPHub).", $$"""
            {
              "type": "object",
              "properties": {
                {{ServiceArgument}},
                "action": { "type": "string", "enum": ["start", "stop", "restart", "install", "update", "check_updates", "check_hub_update"] },
                "force": { "type": "boolean", "description": "update: reinstall even when up to date." },
                "wait_seconds": { "type": "integer", "minimum": 0, "maximum": 120 }
              },
              "required": ["action"]
            }
            """),
        Define("set_auto_start", "Whether MCPHub starts a server when it starts itself.", $$"""
            { "type": "object", "properties": { {{ServiceArgument}}, "enabled": { "type": "boolean" } }, "required": ["service", "enabled"] }
            """),
        Define("read_config", "Read one of a server's configuration files. A file that only exists as a shipped template is put in place first, as the desktop's Config button does.", $$"""
            { "type": "object", "properties": { {{ServiceArgument}}, "file": { "type": "string", "description": "The file name, from hub__services. Default: the main configuration." } }, "required": ["service"] }
            """),
        Define("write_config", "Replace one of a server's configuration files. JSON files must parse. Every configuration file of the server is copied to config-backups first. Restart the server for it to read the change.", $$"""
            {
              "type": "object",
              "properties": {
                {{ServiceArgument}},
                "file": { "type": "string" },
                "content": { "type": "string" },
                "expected_version": { "type": "string", "description": "The version hub__read_config returned; the write is refused if the file changed since." }
              },
              "required": ["service", "content"]
            }
            """),

        // ---- logs ----
        Define("logs", "Which logs the hub holds this session (the proxy's, and each server's output), and how many lines each.", NoArguments),
        Define("read_log", "The most recent lines of one log, oldest first.", """
            {
              "type": "object",
              "properties": {
                "source": { "type": "string", "description": "A name from hub__logs." },
                "limit": { "type": "integer", "minimum": 1, "maximum": 5000, "description": "Default 1000." },
                "contains": { "type": "string", "description": "Only lines containing this, ignoring case." }
              },
              "required": ["source"]
            }
            """),
        Define("clear_log", "Empty one log's buffer.", """
            { "type": "object", "properties": { "source": { "type": "string" } }, "required": ["source"] }
            """),

        // ---- proxy ----
        Define("proxy", "The proxy's endpoint, every connected server with its state, and the servers you added yourself.", NoArguments),
        Define("refresh_upstream", "Reconnect one server (and report what changed about its tools), or every server.", """
            { "type": "object", "properties": { "key": { "type": "string", "description": "The server's key. Omit to refresh every server." } } }
            """),
        Define("save_user_server", "Add a server to the proxy, or change one you added. The token is kept in the secret store, never in settings.", """
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "description": "Omit to add a new server." },
                "name": { "type": "string" },
                "kind": { "type": "string", "enum": ["http", "stdio"] },
                "endpoint": { "type": "string", "description": "http: the MCP endpoint URL." },
                "command": { "type": "string", "description": "stdio: the program to run." },
                "arguments": { "type": "array", "items": { "type": "string" } },
                "auth": { "type": "string", "enum": ["none", "bearer", "header", "environment"] },
                "auth_name": { "type": "string", "description": "header: the header name (default X-API-Key). environment: the variable (default MCP_AUTH_TOKEN)." },
                "token": { "type": "string", "description": "Set or replace the token. Omit to keep it." },
                "clear_token": { "type": "boolean" },
                "enabled": { "type": "boolean" }
              }
            }
            """),
        Define("remove_user_server", "Remove a server you added, and its token.", """
            { "type": "object", "properties": { "id": { "type": "string" } }, "required": ["id"] }
            """),

        // ---- diagnostics ----
        Define("diagnostics", "Every tool the proxy aggregates, grouped by server, with each server's state and last error — whatever any caller is granted.", NoArguments),

        // ---- recipes ----
        Define("recipes", "Every recipe, or those matching a search.", """
            { "type": "object", "properties": { "query": { "type": "string" } } }
            """),
        Define("save_recipe", "Add a recipe, or replace the fields of one. Saved as yours, not an agent's.", """
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "description": "Omit to add." },
                "title": { "type": "string" },
                "when": { "type": "string" },
                "then": { "type": "string" },
                "services": { "type": "array", "items": { "type": "string" } },
                "notes": { "type": "string" }
              },
              "required": ["title", "when", "then"]
            }
            """),
        Define("delete_recipe", "Remove a recipe.", """
            { "type": "object", "properties": { "id": { "type": "string" } }, "required": ["id"] }
            """),

        // ---- router ----
        Define("router", "The Model Router: listener, outputs, the default, and which users are routed where with their activity.", NoArguments),
        Define("router_listener", "Start or stop the Router, or change where it listens (refused where the deployment decides that).", """
            {
              "type": "object",
              "properties": {
                "action": { "type": "string", "enum": ["start", "stop", "apply"] },
                "bind_address": { "type": "string" },
                "port": { "type": "integer", "minimum": 1, "maximum": 65535 },
                "start_on_launch": { "type": "boolean" }
              },
              "required": ["action"]
            }
            """),
        Define("router_save_output", "Add a model output, or change one. The upstream key is write-only.", """
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "description": "Omit to add." },
                "name": { "type": "string" },
                "base_url": { "type": "string" },
                "model": { "type": "string" },
                "api_key": { "type": "string", "description": "Set or replace the upstream key. Omit to keep it." },
                "clear_key": { "type": "boolean" }
              },
              "required": ["name", "base_url"]
            }
            """),
        Define("router_remove_output", "Remove a model output.", """
            { "type": "object", "properties": { "id": { "type": "string" } }, "required": ["id"] }
            """),
        Define("router_test_output", "Ask an output's provider for its models. Costs nothing.", """
            { "type": "object", "properties": { "id": { "type": "string" } }, "required": ["id"] }
            """),
        Define("router_set_default", "Where users without an output of their own go. Omit the id for no default.", """
            { "type": "object", "properties": { "id": { "type": "string" } } }
            """),
        Define("router_set_route", "Let a user use the Router, sending it to an output or (omit output) the default.", """
            { "type": "object", "properties": { "user": { "type": "string", "description": "The user's id." }, "output": { "type": "string" } }, "required": ["user"] }
            """),
        Define("router_remove_route", "Take a user's Router access away.", """
            { "type": "object", "properties": { "user": { "type": "string" } }, "required": ["user"] }
            """),

        // ---- settings ----
        Define("settings", "MCPHub's settings that make sense without a desktop, which of them the deployment decides, and the feature switches.", NoArguments),
        Define("set_settings", "Change settings. Anything the deployment pins is refused rather than silently ignored.", """
            {
              "type": "object",
              "properties": {
                "shared_servers_folder": { "type": "string", "description": "Empty for the default. Takes effect after a restart." },
                "flavor": { "type": "string", "enum": ["SelfContained", "FrameworkDependent"] },
                "auto_check_hub_updates": { "type": "boolean" },
                "github_token": { "type": "string" },
                "clear_github_token": { "type": "boolean" },
                "switches": { "type": "object", "additionalProperties": { "type": "boolean" }, "description": "Switch name (from hub__settings) to value." }
              }
            }
            """),

        // ---- backup ----
        Define("backup_categories", "What a settings archive can hold.", NoArguments),
        Define("backup_export", "Write a settings archive, the same format the desktop's Settings page writes. Returned as base64.", """
            {
              "type": "object",
              "properties": {
                "categories": { "type": "array", "items": { "type": "string" } },
                "password": { "type": "string", "description": "Encrypts the archive. Required for Secrets." }
              },
              "required": ["categories"]
            }
            """),
        Define("backup_inspect", "What an archive holds, read without its password.", """
            { "type": "object", "properties": { "archive": { "type": "string", "description": "The archive, base64." } }, "required": ["archive"] }
            """),
        Define("backup_import", "Apply chosen categories of an archive. Recipes, users and grants are merged; the rest is replaced. Settings the deployment decides are put back afterwards.", """
            {
              "type": "object",
              "properties": {
                "archive": { "type": "string", "description": "The archive, base64." },
                "categories": { "type": "array", "items": { "type": "string" } },
                "password": { "type": "string" }
              },
              "required": ["archive", "categories"]
            }
            """),
    ];

    private readonly IServiceProvider _services;
    private readonly ILogger<HubAdminToolProvider> _logger;

    /// <param name="services">Read per call, not in the constructor: several of what these tools drive —
    /// the proxy's handlers, the tool catalogue — are themselves built from the list of tool providers
    /// this one is part of.</param>
    public HubAdminToolProvider(IServiceProvider services, ILogger<HubAdminToolProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);
        _services = services;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Key => HubAdmin.ProviderKey;

    /// <inheritdoc />
    public string DisplayName => "Hub administration";

    /// <inheritdoc />
    public IReadOnlyList<Tool> Tools => ToolDefinitions;

    private T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    /// <inheritdoc />
    public async ValueTask<CallToolResult> CallAsync(string toolName, IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        try
        {
            return toolName switch
            {
                "services" => await ServicesAsync(cancellationToken),
                "service_action" => await ServiceActionAsync(arguments, cancellationToken),
                "set_auto_start" => await SetAutoStartAsync(arguments, cancellationToken),
                "read_config" => ReadConfig(arguments),
                "write_config" => WriteConfig(arguments),
                "logs" => Logs(),
                "read_log" => ReadLog(arguments),
                "clear_log" => ClearLog(arguments),
                "proxy" => Proxy(),
                "refresh_upstream" => await RefreshUpstreamAsync(arguments, cancellationToken),
                "save_user_server" => await SaveUserServerAsync(arguments, cancellationToken),
                "remove_user_server" => await RemoveUserServerAsync(arguments, cancellationToken),
                "diagnostics" => Diagnostics(),
                "recipes" => Recipes(arguments),
                "save_recipe" => SaveRecipe(arguments),
                "delete_recipe" => DeleteRecipe(arguments),
                "router" => Router(),
                "router_listener" => await RouterListenerAsync(arguments, cancellationToken),
                "router_save_output" => RouterSaveOutput(arguments),
                "router_remove_output" => RouterRemoveOutput(arguments),
                "router_test_output" => await RouterTestOutputAsync(arguments, cancellationToken),
                "router_set_default" => RouterSetDefault(arguments),
                "router_set_route" => RouterSetRoute(arguments),
                "router_remove_route" => RouterRemoveRoute(arguments),
                "settings" => Settings(),
                "set_settings" => await SetSettingsAsync(arguments, cancellationToken),
                "backup_categories" => BackupCategories(),
                "backup_export" => BackupExport(arguments),
                "backup_inspect" => BackupInspect(arguments),
                "backup_import" => await BackupImportAsync(arguments, cancellationToken),
                _ => Failed("hub.unknown_tool", $"Unknown hub tool '{toolName}'."),
            };
        }
        catch (HubAdminException ex)
        {
            return Failed(ex.Code, ex.Message, ex.Remedy);
        }
        catch (Core.Backup.SettingsArchiveException ex)
        {
            return Failed("hub.archive", ex.Message);
        }
        catch (Core.Recipes.RecipeValidationException ex)
        {
            return Failed("hub.invalid", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return Failed("hub.invalid", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Failed("hub.unavailable", ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "hub__{Tool} failed.", toolName);
            return Failed("hub.failed", $"hub__{toolName} failed: {ex.Message}");
        }
    }

    // ---- shared helpers -------------------------------------------------------------------------

    /// <summary>A service by its name, key or display name.</summary>
    private ManagedService FindService(string reference)
    {
        var manager = Get<IServiceManager>();
        return manager.Services.FirstOrDefault(s =>
                   string.Equals(s.Catalog.Name, reference, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(s.Catalog.Key, reference, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(s.Catalog.DisplayName, reference, StringComparison.OrdinalIgnoreCase))
               ?? throw new HubAdminException("hub.no_such_service", $"No server is called '{reference}'.", "See hub__services.");
    }

    private static Tool Define(string name, string description, string schema) => new()
    {
        Name = name,
        Description = description,
        InputSchema = Schema(schema),
    };

    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Text(IReadOnlyDictionary<string, JsonElement>? arguments, string name) =>
        OptionalText(arguments, name) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new HubAdminException("hub.bad_argument", $"'{name}' is required.");

    /// <summary>The string, or null when absent. An empty string is returned as such: for some fields it means "clear".</summary>
    private static string? OptionalText(IReadOnlyDictionary<string, JsonElement>? arguments, string name)
    {
        if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new HubAdminException("hub.bad_argument", $"'{name}' must be a string.");
    }

    private static bool? OptionalBool(IReadOnlyDictionary<string, JsonElement>? arguments, string name)
    {
        if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new HubAdminException("hub.bad_argument", $"'{name}' must be true or false."),
        };
    }

    private static bool Bool(IReadOnlyDictionary<string, JsonElement>? arguments, string name) =>
        OptionalBool(arguments, name) ?? throw new HubAdminException("hub.bad_argument", $"'{name}' is required.");

    private static int? OptionalInt(IReadOnlyDictionary<string, JsonElement>? arguments, string name)
    {
        if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw new HubAdminException("hub.bad_argument", $"'{name}' must be a whole number.");
    }

    private static List<string>? OptionalStrings(IReadOnlyDictionary<string, JsonElement>? arguments, string name)
    {
        if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind != JsonValueKind.Array)
            throw new HubAdminException("hub.bad_argument", $"'{name}' must be a list of strings.");
        return [.. value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String
            ? item.GetString()!
            : throw new HubAdminException("hub.bad_argument", $"'{name}' must be a list of strings."))];
    }

    private static CallToolResult Json<T>(T value, JsonTypeInfo<T> typeInfo) =>
        new() { Content = [new TextContentBlock { Text = JsonSerializer.Serialize(value, typeInfo) }] };

    private static CallToolResult Done(string message) =>
        Json(new HubAdminChange { Message = message }, HubAdminJsonContext.Default.HubAdminChange);

    private static CallToolResult Failed(string code, string reason, string? remedy = null) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(
            new HubAdminError { Code = code, Reason = reason, Remedy = remedy }, HubAdminJsonContext.Default.HubAdminError) }],
    };

    /// <summary>A refusal with a stable code, reported as a tool error rather than a failure.</summary>
    internal sealed class HubAdminException(string code, string message, string? remedy = null) : Exception(message)
    {
        public string Code { get; } = code;
        public string? Remedy { get; } = remedy;
    }
}
