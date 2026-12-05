using System.Text.Json;
using MCPHub.Core.Administration;
using MCPHub.Core.Settings;
using MCPHub.Hub.Proxy;
using MCPHub.Proxy;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace MCPHub.Hub.Administration;

public sealed partial class HubAdminToolProvider
{
    private const string UserServerPrefix = "user-";

    private CallToolResult Proxy()
    {
        var coordinator = Get<ProxyCoordinator>();
        var host = coordinator.Host;
        var registry = coordinator.Registry;
        var settings = Get<ISettingsStore>().Current;
        var secrets = Get<ISecretStore>();

        return Json(new HubProxyStatus
        {
            Running = host.IsRunning,
            EndpointUrl = host.EndpointUrl,
            BindAddress = host.BindAddress,
            Port = host.Port,
            ListenerPin = Get<IHubDeployment>().PinFor(DeploymentSettings.ProxyListener),
            StartOnLaunch = settings.StartProxyOnLaunch,
            ToolCount = registry.Catalog.Tools.Count + LocalProviders().Sum(p => p.Tools.Count),
            Upstreams = [.. registry.Upstreams
                .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(u => new HubUpstream
                {
                    Key = u.Key,
                    DisplayName = u.DisplayName,
                    Endpoint = u.Endpoint,
                    State = u.State,
                    LastError = u.LastError,
                    ToolCount = u.ToolCount,
                    UserAdded = u.Key.StartsWith(UserServerPrefix, StringComparison.Ordinal),
                })],
            UserServers = [.. settings.UserServers.Select(d => Describe(d, secrets))],
        }, HubAdminJsonContext.Default.HubProxyStatus);
    }

    private IEnumerable<ILocalToolProvider> LocalProviders() => _services.GetServices<ILocalToolProvider>();

    private static HubUserServer Describe(UserMcpServerDefinition definition, ISecretStore secrets) => new()
    {
        Id = definition.Id,
        Key = definition.Key,
        DisplayName = definition.DisplayName,
        Kind = definition.Kind,
        Endpoint = definition.Endpoint,
        Command = definition.Command,
        Arguments = [.. definition.Arguments],
        Enabled = definition.Enabled,
        Auth = definition.Auth,
        AuthHeaderName = definition.AuthHeaderName,
        AuthEnvironmentVariable = definition.AuthEnvironmentVariable,
        HasToken = secrets.Has(definition.SecretKey),
    };

    private async Task<CallToolResult> RefreshUpstreamAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var registry = Get<ProxyCoordinator>().Registry;
        var key = OptionalText(arguments, "key");

        if (string.IsNullOrWhiteSpace(key))
        {
            await registry.ReconnectAllAsync(cancellationToken);
            var upstreams = registry.Upstreams;
            var faulted = upstreams.Count(u => u.State == UpstreamState.Faulted);
            return Json(new HubRefreshResult
            {
                Message = $"Refreshed {upstreams.Count} server(s)" + (faulted > 0 ? $"; {faulted} could not be reached." : "."),
                Reconnected = upstreams.Count - faulted,
                Faulted = faulted,
            }, HubAdminJsonContext.Default.HubRefreshResult);
        }

        var before = registry.Upstreams.FirstOrDefault(u => string.Equals(u.Key, key, StringComparison.Ordinal))
            ?? throw new HubAdminException("hub.no_such_server", $"No server with the key '{key}' is connected to the proxy.", "See hub__proxy.");
        // Tools is replaced on a reconnect, never mutated, so this reference is the "before".
        var toolsBefore = before.Tools;
        var wasConnected = before.State == UpstreamState.Connected;

        await registry.ReconnectAsync(key, cancellationToken);

        var after = registry.Upstreams.First(u => string.Equals(u.Key, key, StringComparison.Ordinal));
        var diff = ToolCatalogDiff.Compare(toolsBefore, after.Tools);
        var connected = after.State == UpstreamState.Connected;
        return Json(new HubRefreshResult
        {
            Message = !connected
                ? $"{after.DisplayName} could not be reached: {after.LastError ?? "no reason given"}."
                : !wasConnected
                    ? $"{after.DisplayName} is connected with {after.ToolCount} tool(s); it was not connected before, so every tool counts as added."
                    : diff.HasChanges
                        ? $"{after.DisplayName}: {diff.Count(ToolChangeKind.Added)} added, {diff.Count(ToolChangeKind.Renamed)} renamed, "
                          + $"{diff.Count(ToolChangeKind.Changed)} changed, {diff.Count(ToolChangeKind.Removed)} removed."
                        : $"{after.DisplayName}: no changes to its {after.ToolCount} tool(s).",
            Reconnected = connected ? 1 : 0,
            Faulted = connected ? 0 : 1,
            Changes = new HubToolChanges
            {
                Key = after.Key,
                DisplayName = after.DisplayName,
                State = after.State,
                LastError = after.LastError,
                Before = diff.ToolCountBefore,
                After = diff.ToolCountAfter,
                Unchanged = diff.UnchangedCount,
                Changes = [.. diff.Changes.Select(c => new HubToolChange(c.Kind, c.Name, c.PreviousName, [.. c.Details]))],
            },
        }, HubAdminJsonContext.Default.HubRefreshResult);
    }

    private async Task<CallToolResult> SaveUserServerAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var store = Get<ISettingsStore>();
        var secrets = Get<ISecretStore>();
        var servers = store.Current.UserServers;
        var id = OptionalText(arguments, "id");

        UserMcpServerDefinition definition;
        bool adding;
        if (string.IsNullOrWhiteSpace(id))
        {
            definition = new UserMcpServerDefinition();
            adding = true;
        }
        else
        {
            definition = servers.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal))
                ?? throw new HubAdminException("hub.no_such_server", $"No added server has the id '{id}'.", "See hub__proxy.");
            adding = false;
        }

        // Validated on a copy, so a refused change leaves the stored definition as it was.
        var draft = new UserMcpServerDefinition
        {
            Id = definition.Id,
            DisplayName = OptionalText(arguments, "name")?.Trim() ?? definition.DisplayName,
            Kind = OptionalText(arguments, "kind") is { } kind
                ? kind.ToLowerInvariant() switch
                {
                    "http" => McpTransportKind.Http,
                    "stdio" => McpTransportKind.Stdio,
                    _ => throw new HubAdminException("hub.bad_argument", "'kind' must be http or stdio."),
                }
                : definition.Kind,
            Endpoint = OptionalText(arguments, "endpoint")?.Trim() ?? definition.Endpoint,
            Command = OptionalText(arguments, "command")?.Trim() ?? definition.Command,
            Arguments = OptionalStrings(arguments, "arguments") ?? [.. definition.Arguments],
            Enabled = OptionalBool(arguments, "enabled") ?? definition.Enabled,
            Auth = OptionalText(arguments, "auth") is { } auth
                ? auth.ToLowerInvariant() switch
                {
                    "none" => McpAuthKind.None,
                    "bearer" => McpAuthKind.BearerToken,
                    "header" => McpAuthKind.HeaderToken,
                    "environment" => McpAuthKind.EnvironmentToken,
                    _ => throw new HubAdminException("hub.bad_argument", "'auth' must be none, bearer, header or environment."),
                }
                : definition.Auth,
            AuthHeaderName = definition.AuthHeaderName,
            AuthEnvironmentVariable = definition.AuthEnvironmentVariable,
        };

        if (OptionalText(arguments, "auth_name") is { } authName)
        {
            draft.AuthHeaderName = draft.Auth == McpAuthKind.HeaderToken ? NullIfBlank(authName) : null;
            draft.AuthEnvironmentVariable = draft.Auth == McpAuthKind.EnvironmentToken ? NullIfBlank(authName) : null;
        }

        if (draft.Kind == McpTransportKind.Http)
        {
            if (!Uri.TryCreate(draft.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw new HubAdminException("hub.bad_argument", "An http server needs an http:// or https:// endpoint.");
            if (draft.Auth == McpAuthKind.EnvironmentToken)
                throw new HubAdminException("hub.bad_argument", "An http server sends its token in a header: choose bearer or header.");
            draft.Command = null;
            draft.Arguments = [];
        }
        else
        {
            if (string.IsNullOrWhiteSpace(draft.Command))
                throw new HubAdminException("hub.bad_argument", "A stdio server needs a command to run.");
            if (draft.Auth is McpAuthKind.BearerToken or McpAuthKind.HeaderToken)
                throw new HubAdminException("hub.bad_argument", "A stdio server gets its token in an environment variable: choose environment.");
            draft.Endpoint = null;
        }

        if (string.IsNullOrWhiteSpace(draft.DisplayName))
            draft.DisplayName = draft.Kind == McpTransportKind.Http ? new Uri(draft.Endpoint!).Host : Path.GetFileNameWithoutExtension(draft.Command!);

        if (servers.Any(s => s.Id != draft.Id && string.Equals(s.Key, draft.Key, StringComparison.Ordinal)))
            throw new HubAdminException("hub.duplicate", $"Another added server already uses the key '{draft.Key}'.", "Give this one a different name.");

        if (adding)
        {
            servers.Add(draft);
        }
        else
        {
            servers[servers.IndexOf(definition)] = draft;
        }

        if (OptionalBool(arguments, "clear_token") == true)
            secrets.Set(draft.SecretKey, null);
        else if (OptionalText(arguments, "token") is { Length: > 0 } token)
            secrets.Set(draft.SecretKey, token);

        await store.SaveAsync(cancellationToken);
        await Get<ProxyCoordinator>().RefreshUserServersAsync();
        return Json(Describe(draft, secrets), HubAdminJsonContext.Default.HubUserServer);
    }

    private async Task<CallToolResult> RemoveUserServerAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var id = Text(arguments, "id");
        var store = Get<ISettingsStore>();
        var definition = store.Current.UserServers.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal))
            ?? throw new HubAdminException("hub.no_such_server", $"No added server has the id '{id}'.");
        store.Current.UserServers.Remove(definition);
        Get<ISecretStore>().Set(definition.SecretKey, null);
        await store.SaveAsync(cancellationToken);
        await Get<ProxyCoordinator>().RefreshUserServersAsync();
        return Done($"{definition.DisplayName} was removed from the proxy.");
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ---- diagnostics ----------------------------------------------------------------------------

    private CallToolResult Diagnostics()
    {
        var coordinator = Get<ProxyCoordinator>();
        var registry = coordinator.Registry;
        var groups = new List<HubDiagnosticServer>();

        // The hub's own tools first: they are there whatever is connected.
        foreach (var provider in LocalProviders().OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            groups.Add(new HubDiagnosticServer
            {
                Key = provider.Key,
                DisplayName = provider.DisplayName,
                Kind = ToolGroupKind.Hub,
                State = coordinator.Host.IsRunning ? "Built in" : "Proxy stopped",
                Tools = [.. provider.Tools.Select(t => new HubDiagnosticTool(
                    t.Name, provider.Key + ProxyConstants.NamespaceSeparator + t.Name, t.Description))],
            });
        }

        foreach (var upstream in registry.Upstreams.OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            groups.Add(new HubDiagnosticServer
            {
                Key = upstream.Key,
                DisplayName = upstream.DisplayName,
                Kind = ToolGroupKind.Service,
                State = upstream.State.ToString(),
                Endpoint = upstream.Endpoint,
                LastError = upstream.LastError,
                Tools = [.. upstream.Tools.Select(t => new HubDiagnosticTool(
                    t.Name, upstream.Key + ProxyConstants.NamespaceSeparator + t.Name, t.Description))],
            });
        }

        return Json(new HubDiagnostics
        {
            ProxyRunning = coordinator.Host.IsRunning,
            EndpointUrl = coordinator.Host.EndpointUrl,
            Servers = registry.Upstreams.Count,
            ConnectedServers = registry.Upstreams.Count(u => u.State == UpstreamState.Connected),
            ToolCount = groups.Sum(g => g.Tools.Length),
            Groups = [.. groups],
        }, HubAdminJsonContext.Default.HubDiagnostics);
    }
}
