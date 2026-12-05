using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MCPHub.Core.Administration;
using MCPHub.Core.Catalog;
using MCPHub.Core.Infrastructure;
using MCPHub.Core.Logging;
using MCPHub.Core.Management;
using MCPHub.Core.Models;
using MCPHub.Core.Process;
using MCPHub.Core.Services;
using MCPHub.Core.Settings;
using MCPHub.Proxy;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace MCPHub.Hub.Administration;

public sealed partial class HubAdminToolProvider
{
    /// <summary>Largest configuration file these tools read or write. Config files are small; anything
    /// bigger is not one, and would not survive a round trip through a text box anyway.</summary>
    public const int MaxConfigBytes = 1024 * 1024;

    // ---- services -------------------------------------------------------------------------------

    private async Task<CallToolResult> ServicesAsync(CancellationToken cancellationToken)
    {
        var manager = Get<IServiceManager>();
        await manager.RefreshInstalledAsync(cancellationToken);
        foreach (var service in manager.Services)
        {
            if (service.LatestVersion is null)
                manager.ApplyCachedLatest(service);
        }

        var autoStart = Get<ISettingsStore>().Current.AutoStartServices;
        var services = manager.Services
            .OrderBy(s => s.Catalog.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(s => new HubService
            {
                Name = s.Catalog.Name,
                Key = s.Catalog.Key,
                DisplayName = s.Catalog.DisplayName,
                Description = s.Catalog.Description,
                RepositoryUrl = s.Catalog.RepositoryUrl,
                Installed = s.IsInstalled,
                InstalledVersion = s.InstalledVersion,
                LatestVersion = s.LatestVersion,
                UpdateStatus = s.UpdateStatus,
                RunState = s.RunState,
                Port = s.Port,
                EndpointUrl = s.EndpointUrl,
                ProcessId = s.ProcessId,
                StartedAt = s.StartedAt,
                AutoStart = autoStart.Contains(s.Catalog.Name, StringComparer.OrdinalIgnoreCase),
                InstallFolder = s.InstallFolder,
                ConfigFiles = [.. ServiceConfigLocator.Locate(s.Catalog, s.InstallFolder).Select(l => DescribeConfig(s, l))],
            })
            .ToArray();

        return Json(new HubServiceList
        {
            ServersFolder = manager.ServersFolder,
            Flavor = manager.Flavor,
            Services = services,
        }, HubAdminJsonContext.Default.HubServiceList);
    }

    private static HubConfigFile DescribeConfig(ManagedService service, ConfigFileLocation location)
    {
        var exists = location.Path is not null && File.Exists(location.Path);
        var template = location.Path is null
            ? null
            : Path.Combine(Path.GetDirectoryName(location.Path) ?? service.InstallFolder, ConfigFileResolver.ExampleFileNameFor(Path.GetFileName(location.Path)));
        var shipped = Path.Combine(service.InstallFolder, ConfigFileResolver.ExampleFileNameFor(location.FileName));
        return new HubConfigFile
        {
            FileName = location.FileName,
            Label = ConfigFileResolver.DescribeFileName(location.FileName, service.Catalog.Name),
            IsPrimary = location.IsPrimary,
            Path = location.Path,
            Source = location.Source,
            Exists = exists,
            HasTemplate = !exists && ((template is not null && File.Exists(template)) || File.Exists(shipped)),
            Problem = location.Problem,
        };
    }

    /// <summary>
    /// The one place a console's Start / Install / Update buttons go. The work is the agent-management
    /// provider's — the same serialised, logged operations an agent gets — but reached here directly, so
    /// the agent-management switches (which decide what <em>agents</em> may do) do not decide what an
    /// administrator may.
    /// </summary>
    private async Task<CallToolResult> ServiceActionAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var action = Text(arguments, "action");
        var management = _services.GetServices<ILocalToolProvider>().OfType<AgentManagementToolProvider>().FirstOrDefault()
            ?? throw new HubAdminException("hub.unavailable", "This hub has no service management.");

        var forwarded = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var name in new[] { "service", "force", "wait_seconds" })
        {
            if (arguments is not null && arguments.TryGetValue(name, out var value))
                forwarded[name] = value;
        }

        var tool = action switch
        {
            "start" or "stop" or "restart" or "install" or "update" => action,
            "check_updates" => "check_service_updates",
            "check_hub_update" => "check_hub_update",
            _ => throw new HubAdminException("hub.bad_argument", $"Unknown action '{action}'."),
        };

        if (tool is not ("check_service_updates" or "check_hub_update"))
            Text(arguments, "service");

        return await management.CallAsync(tool, forwarded, cancellationToken);
    }

    private async Task<CallToolResult> SetAutoStartAsync(IReadOnlyDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var service = FindService(Text(arguments, "service"));
        var enabled = Bool(arguments, "enabled");
        var settings = Get<ISettingsStore>();
        var list = settings.Current.AutoStartServices;
        list.RemoveAll(name => string.Equals(name, service.Catalog.Name, StringComparison.OrdinalIgnoreCase));
        if (enabled)
            list.Add(service.Catalog.Name);
        await settings.SaveAsync(cancellationToken);
        return Done(enabled
            ? $"{service.Catalog.DisplayName} starts with MCPHub."
            : $"{service.Catalog.DisplayName} no longer starts with MCPHub.");
    }

    // ---- configuration files --------------------------------------------------------------------

    private (ManagedService Service, ConfigFileLocation Location) FindConfig(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var service = FindService(Text(arguments, "service"));
        var fileName = OptionalText(arguments, "file");
        var location = string.IsNullOrWhiteSpace(fileName)
            ? ServiceConfigLocator.Locate(service.Catalog, service.InstallFolder)[0]
            : ServiceConfigLocator.Locate(service.Catalog, service.InstallFolder, fileName)
              ?? throw new HubAdminException("hub.no_such_file",
                  $"{service.Catalog.DisplayName} has no configuration file called '{fileName}'.", "See the configFiles of hub__services.");

        if (location.Problem is { } problem || location.Path is null)
            throw new HubAdminException("hub.config_unlocatable", location.Problem ?? "Where this file lives could not be worked out.");
        return (service, location);
    }

    private CallToolResult ReadConfig(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var (service, location) = FindConfig(arguments);
        var resolution = ConfigFileResolver.Resolve(location, service.InstallFolder);
        if (!resolution.Exists)
        {
            throw new HubAdminException("hub.config_missing",
                resolution.Problem ?? $"{location.FileName} does not exist yet and no template ships with {service.Catalog.DisplayName}.",
                service.IsInstalled ? "Write it with hub__write_config." : "Install the server first.");
        }

        var info = new FileInfo(resolution.Path!);
        if (info.Length > MaxConfigBytes)
            throw new HubAdminException("hub.config_too_large", $"{location.FileName} is larger than {MaxConfigBytes / 1024} KB, so it is not edited here.");

        var content = File.ReadAllText(info.FullName);
        return Json(new HubConfigContent
        {
            Service = service.Catalog.Name,
            FileName = location.FileName,
            Path = info.FullName,
            Source = location.Source,
            Content = content,
            CreatedFromTemplate = resolution.Outcome == ConfigFileOutcome.CreatedFromExample,
            LastWriteUtc = info.LastWriteTimeUtc,
            Version = VersionOf(content),
        }, HubAdminJsonContext.Default.HubConfigContent);
    }

    private CallToolResult WriteConfig(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var (service, location) = FindConfig(arguments);
        var content = OptionalText(arguments, "content")
            ?? throw new HubAdminException("hub.bad_argument", "'content' is required.");
        if (Encoding.UTF8.GetByteCount(content) > MaxConfigBytes)
            throw new HubAdminException("hub.config_too_large", $"That is larger than {MaxConfigBytes / 1024} KB.");

        var path = location.Path!;
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                // The same leniency the services' own configuration loader has.
                using var _ = JsonDocument.Parse(content, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
            }
            catch (JsonException ex)
            {
                throw new HubAdminException("hub.config_invalid",
                    $"{location.FileName} would not be valid JSON (line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}): {ex.Message}",
                    "Nothing was written.");
            }
        }

        if (OptionalText(arguments, "expected_version") is { Length: > 0 } expected
            && File.Exists(path)
            && !string.Equals(VersionOf(File.ReadAllText(path)), expected, StringComparison.Ordinal))
        {
            throw new HubAdminException("hub.config_changed",
                $"{location.FileName} changed since it was read, so it was not overwritten.",
                "Reload it, then make your change again.");
        }

        // Every file the server reads is copied first, the same backup an update takes, so a bad edit
        // can be undone from config-backups whatever else changed.
        ConfigBackupResult? backup;
        try
        {
            backup = ServiceConfigBackup.Create(
                service,
                Path.Combine(Get<IAppPaths>().DataDirectory, ServiceConfigBackup.FolderName),
                service.InstalledVersion,
                "edit",
                DateTimeOffset.Now);
        }
        catch (IOException ex)
        {
            throw new HubAdminException("hub.backup_failed", ex.Message, "Nothing was written.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".mcphub-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, path, overwrite: true);

        var running = service.RunState is ServiceRunState.Running or ServiceRunState.Starting or ServiceRunState.Unhealthy;
        Get<ILogStore>().Append(service.Catalog.Name, new LogLine(DateTimeOffset.Now, LogStream.Info,
            $"[MCPHub] {location.FileName} was changed from the web console" + (backup is null ? "." : $"; the previous files are in {backup.Folder}.")));

        return Json(new HubConfigSaved
        {
            Message = running
                ? $"{location.FileName} saved. Restart {service.Catalog.DisplayName} for it to read the change."
                : $"{location.FileName} saved.",
            Path = path,
            Version = VersionOf(content),
            BackupFolder = backup?.Folder,
            RestartNeeded = running,
        }, HubAdminJsonContext.Default.HubConfigSaved);
    }

    /// <summary>A short hash standing for one exact content.</summary>
    internal static string VersionOf(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..16].ToLowerInvariant();

    // ---- logs -----------------------------------------------------------------------------------

    private CallToolResult Logs()
    {
        var store = Get<ILogStore>();
        var sources = store.Services
            .OrderBy(name => name == LogStoreLoggerProvider.ProxyLogKey ? 0 : 1)
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new HubLogSource { Name = name, Lines = store.Snapshot(name).Count })
            .ToArray();
        return Json(new HubLogSources { Capacity = store.Capacity, Sources = sources }, HubAdminJsonContext.Default.HubLogSources);
    }

    private CallToolResult ReadLog(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var store = Get<ILogStore>();
        var source = Text(arguments, "source");
        var limit = Math.Clamp(OptionalInt(arguments, "limit") ?? 1000, 1, Math.Max(1, store.Capacity));
        var contains = OptionalText(arguments, "contains");

        var lines = store.Snapshot(source);
        IEnumerable<LogLine> matching = lines;
        if (!string.IsNullOrEmpty(contains))
            matching = matching.Where(l => l.Text.Contains(contains, StringComparison.OrdinalIgnoreCase));
        var selected = matching.ToList();
        var truncated = selected.Count > limit;

        return Json(new HubLog
        {
            Source = source,
            Total = lines.Count,
            Truncated = truncated,
            Lines = [.. selected.Skip(Math.Max(0, selected.Count - limit)).Select(l => new HubLogLine(l.Timestamp, l.Stream, l.Text))],
        }, HubAdminJsonContext.Default.HubLog);
    }

    private CallToolResult ClearLog(IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var source = Text(arguments, "source");
        Get<ILogStore>().Clear(source);
        return Done($"The {source} log was cleared.");
    }
}
