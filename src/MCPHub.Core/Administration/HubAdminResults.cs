using System.Text.Json.Serialization;
using MCPHub.Core.Backup;
using MCPHub.Core.Logging;
using MCPHub.Core.Models;
using MCPHub.Core.Recipes;
using MCPHub.Core.Settings;
using MCPHub.Proxy;

namespace MCPHub.Core.Administration;

// What the hub__* tools answer with. Public, and in Core rather than beside the provider, so a client
// (the web console) can read them as the same types the hub wrote.

/// <summary>A failed hub__ call, in the same shape as the users__ and permissions__ tools'.</summary>
public sealed record HubAdminError
{
    public string Code { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string? Remedy { get; init; }
}

/// <summary>A change that has nothing else to report.</summary>
public sealed record HubAdminChange
{
    public string Message { get; init; } = string.Empty;
}

// ---- services --------------------------------------------------------------------------------

public sealed record HubServiceList
{
    public string ServersFolder { get; init; } = string.Empty;
    public PublishFlavor Flavor { get; init; }
    public HubService[] Services { get; init; } = [];
}

public sealed record HubService
{
    public string Name { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string RepositoryUrl { get; init; } = string.Empty;
    public bool Installed { get; init; }
    public string? InstalledVersion { get; init; }
    public string? LatestVersion { get; init; }
    public UpdateStatus UpdateStatus { get; init; }
    public ServiceRunState RunState { get; init; }
    public int? Port { get; init; }
    public string? EndpointUrl { get; init; }
    public int? ProcessId { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public bool AutoStart { get; init; }
    public string InstallFolder { get; init; } = string.Empty;
    public HubConfigFile[] ConfigFiles { get; init; } = [];
}

/// <summary>One of a service's configuration files, found the way the service itself would find it.</summary>
public sealed record HubConfigFile
{
    public string FileName { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
    public string? Path { get; init; }
    public string Source { get; init; } = string.Empty;
    public bool Exists { get; init; }

    /// <summary>Only a template ships with the service; reading the file puts it in place.</summary>
    public bool HasTemplate { get; init; }
    public string? Problem { get; init; }
}

public sealed record HubConfigContent
{
    public string Service { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;

    /// <summary>The file was just copied from its shipped template, so this is the template's text.</summary>
    public bool CreatedFromTemplate { get; init; }
    public DateTimeOffset LastWriteUtc { get; init; }

    /// <summary>Hash of the content, to hand back on write so a change made meanwhile is not overwritten.</summary>
    public string Version { get; init; } = string.Empty;
}

public sealed record HubConfigSaved
{
    public string Message { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;

    /// <summary>Where the files were copied before this write, or null when there was nothing to copy.</summary>
    public string? BackupFolder { get; init; }

    /// <summary>The service is running and reads its configuration at start, so it needs a restart.</summary>
    public bool RestartNeeded { get; init; }
}

// ---- logs ------------------------------------------------------------------------------------

public sealed record HubLogSources
{
    public int Capacity { get; init; }
    public HubLogSource[] Sources { get; init; } = [];
}

public sealed record HubLogSource
{
    public string Name { get; init; } = string.Empty;
    public int Lines { get; init; }
}

public sealed record HubLog
{
    public string Source { get; init; } = string.Empty;

    /// <summary>Lines the buffer holds for this source, before the filter and limit.</summary>
    public int Total { get; init; }
    public bool Truncated { get; init; }
    public HubLogLine[] Lines { get; init; } = [];
}

public sealed record HubLogLine(DateTimeOffset Time, LogStream Stream, string Text);

// ---- proxy -----------------------------------------------------------------------------------

public sealed record HubProxyStatus
{
    public bool Running { get; init; }
    public string EndpointUrl { get; init; } = string.Empty;
    public string BindAddress { get; init; } = string.Empty;
    public int Port { get; init; }
    public DeploymentPin? ListenerPin { get; init; }
    public bool StartOnLaunch { get; init; }
    public int ToolCount { get; init; }
    public HubUpstream[] Upstreams { get; init; } = [];
    public HubUserServer[] UserServers { get; init; } = [];
}

public sealed record HubUpstream
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Endpoint { get; init; } = string.Empty;
    public UpstreamState State { get; init; }
    public string? LastError { get; init; }
    public int ToolCount { get; init; }

    /// <summary>A server you added yourself, rather than one MCPHub installs.</summary>
    public bool UserAdded { get; init; }
}

public sealed record HubUserServer
{
    public string Id { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public McpTransportKind Kind { get; init; }
    public string? Endpoint { get; init; }
    public string? Command { get; init; }
    public string[] Arguments { get; init; } = [];
    public bool Enabled { get; init; }
    public McpAuthKind Auth { get; init; }
    public string? AuthHeaderName { get; init; }
    public string? AuthEnvironmentVariable { get; init; }
    public bool HasToken { get; init; }
}

public sealed record HubRefreshResult
{
    public string Message { get; init; } = string.Empty;
    public int Reconnected { get; init; }
    public int Faulted { get; init; }

    /// <summary>For a single server: what changed about its tools. Null when every server was refreshed.</summary>
    public HubToolChanges? Changes { get; init; }
}

public sealed record HubToolChanges
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public UpstreamState State { get; init; }
    public string? LastError { get; init; }
    public int Before { get; init; }
    public int After { get; init; }
    public int Unchanged { get; init; }
    public HubToolChange[] Changes { get; init; } = [];
}

public sealed record HubToolChange(ToolChangeKind Kind, string Name, string? PreviousName, string[] Details);

// ---- diagnostics -----------------------------------------------------------------------------

public sealed record HubDiagnostics
{
    public bool ProxyRunning { get; init; }
    public string EndpointUrl { get; init; } = string.Empty;
    public int ConnectedServers { get; init; }
    public int Servers { get; init; }
    public int ToolCount { get; init; }
    public HubDiagnosticServer[] Groups { get; init; } = [];
}

public sealed record HubDiagnosticServer
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public ToolGroupKind Kind { get; init; }
    public string State { get; init; } = string.Empty;
    public string? Endpoint { get; init; }
    public string? LastError { get; init; }
    public HubDiagnosticTool[] Tools { get; init; } = [];
}

public sealed record HubDiagnosticTool(string Name, string ExposedName, string? Description);

// ---- recipes ---------------------------------------------------------------------------------

public sealed record HubRecipes
{
    public string FilePath { get; init; } = string.Empty;
    public int Total { get; init; }
    public Recipe[] Recipes { get; init; } = [];
}

// ---- router ----------------------------------------------------------------------------------

public sealed record HubRouterStatus
{
    public string? LoadError { get; init; }
    public bool Running { get; init; }
    public string EndpointUrl { get; init; } = string.Empty;
    public string BindAddress { get; init; } = string.Empty;
    public string ConfiguredBindAddress { get; init; } = string.Empty;
    public int Port { get; init; }
    public int ConfiguredPort { get; init; }
    public bool StartOnLaunch { get; init; }
    public string? LastError { get; init; }
    public DeploymentPin? ListenerPin { get; init; }
    public string? DefaultOutputId { get; init; }
    public DateTimeOffset? LastRejection { get; init; }

    /// <summary>Set while callers without a key are let into the proxy: the Router always needs one.</summary>
    public string? Warning { get; init; }
    public HubRouterOutput[] Outputs { get; init; } = [];
    public HubRouterRoute[] Routes { get; init; } = [];
}

public sealed record HubRouterOutput
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    public string? Model { get; init; }
    public bool HasKey { get; init; }
}

public sealed record HubRouterRoute
{
    public string UserId { get; init; } = string.Empty;
    public string? UserName { get; init; }
    public bool UserExists { get; init; }
    public bool UserEnabled { get; init; }
    public string? OutputId { get; init; }
    public DateTimeOffset? LastConnected { get; init; }
    public long RequestCount { get; init; }
}

public sealed record HubRouterTest
{
    public string OutputId { get; init; } = string.Empty;
    public bool Succeeded { get; init; }
    public string Summary { get; init; } = string.Empty;
    public double ElapsedMilliseconds { get; init; }
    public int? ModelCount { get; init; }
}

// ---- settings --------------------------------------------------------------------------------

public sealed record HubSettingsView
{
    /// <summary><c>desktop</c> or <c>container</c>.</summary>
    public string Head { get; init; } = string.Empty;
    public string? SharedServersFolder { get; init; }
    public string EffectiveServersFolder { get; init; } = string.Empty;
    public PublishFlavor Flavor { get; init; }
    public bool AutoCheckForHubUpdates { get; init; }
    public bool GithubTokenStored { get; init; }
    public HubSwitch[] Switches { get; init; } = [];

    /// <summary>What the deployment decides; shown read-only.</summary>
    public DeploymentPin[] Pins { get; init; } = [];
}

/// <summary>One on/off setting, and whether the environment holds it.</summary>
public sealed record HubSwitch
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    /// <summary>What applies now — the pin when there is one.</summary>
    public bool Value { get; init; }

    /// <summary>What settings.json holds, which applies once the pin is removed.</summary>
    public bool Stored { get; init; }
    public string? PinnedBy { get; init; }
}

// ---- backup ----------------------------------------------------------------------------------

public sealed record HubBackupCategories
{
    public HubBackupCategory[] Categories { get; init; } = [];
}

public sealed record HubBackupCategory(SettingsCategory Category, string Label, string Description, bool Default, bool NeedsPassword);

public sealed record HubBackupArchive
{
    public string FileName { get; init; } = string.Empty;
    public string ContentBase64 { get; init; } = string.Empty;
    public int Bytes { get; init; }
    public SettingsCategory[] Categories { get; init; } = [];
    public bool Encrypted { get; init; }
}

public sealed record HubBackupImport
{
    public SettingsCategory[] Applied { get; init; } = [];
    public string[] Notes { get; init; } = [];
    public string[] RequiresRestartFor { get; init; } = [];

    /// <summary>Settings the archive carried that the deployment put back, e.g. the container's ports.</summary>
    public string[] KeptFromDeployment { get; init; } = [];
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(HubAdminError))]
[JsonSerializable(typeof(HubAdminChange))]
[JsonSerializable(typeof(HubServiceList))]
[JsonSerializable(typeof(HubConfigContent))]
[JsonSerializable(typeof(HubConfigSaved))]
[JsonSerializable(typeof(HubLogSources))]
[JsonSerializable(typeof(HubLog))]
[JsonSerializable(typeof(HubProxyStatus))]
[JsonSerializable(typeof(HubUserServer))]
[JsonSerializable(typeof(HubRefreshResult))]
[JsonSerializable(typeof(HubDiagnostics))]
[JsonSerializable(typeof(HubRecipes))]
[JsonSerializable(typeof(Recipe))]
[JsonSerializable(typeof(HubRouterStatus))]
[JsonSerializable(typeof(HubRouterOutput))]
[JsonSerializable(typeof(HubRouterTest))]
[JsonSerializable(typeof(HubSettingsView))]
[JsonSerializable(typeof(HubBackupCategories))]
[JsonSerializable(typeof(HubBackupArchive))]
[JsonSerializable(typeof(SettingsArchiveManifest))]
[JsonSerializable(typeof(HubBackupImport))]
public sealed partial class HubAdminJsonContext : JsonSerializerContext;
