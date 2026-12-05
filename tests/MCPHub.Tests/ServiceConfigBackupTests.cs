using System.IO.Compression;
using System.Net;
using System.Text.Json;
using MCPHub.Core.Catalog;
using MCPHub.Core.Infrastructure;
using MCPHub.Core.Logging;
using MCPHub.Core.Models;
using MCPHub.Core.Process;
using MCPHub.Core.Services;
using MCPHub.Core.Services.Github;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MCPHub.Tests;

/// <summary>
/// An update backs up every configuration file a service uses into one folder per update, outside the
/// install folder (GitHub issue #13).
/// </summary>
public class ServiceConfigBackupTests : IDisposable
{
    private const string Main = "RemoteAdminMCPSharp.json";
    private const string Windows = "remote_admin_windows_servers.json";
    private const string Linux = "remote_admin_linux_servers.json";

    private static readonly Func<string, string?> NoEnvironment = _ => null;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcphub-backup-" + Guid.NewGuid().ToString("N"));
    private readonly string _install;
    private readonly string _backups;
    private readonly ManagedService _service;

    public ServiceConfigBackupTests()
    {
        _install = Path.Combine(_root, "data", "servers");
        _backups = Path.Combine(_root, "data", ServiceConfigBackup.FolderName);
        Directory.CreateDirectory(_install);
        _service = new ManagedService(ServiceCatalog.FindByName("RemoteAdminMCPSharp")!, _install) { InstalledVersion = "1.2.0" };
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private string Write(string path, string content)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(_install, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static string Inventories(string windows, string linux) =>
        JsonSerializer.Serialize(new { RemoteAdmin = new { WindowsInventoryPath = windows, LinuxInventoryPath = linux }, Server = new { Port = 5799 } });

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Every_config_file_is_copied_into_one_folder_with_a_manifest()
    {
        Write(Main, Inventories(Windows, Linux));
        Write("RemoteAdminMCPSharp.Local.json", "{\"local\":1}");
        Write(Windows, "{\"win\":1}");
        Write(Linux, "{\"lin\":1}");

        var result = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "v1.3.0", Now, NoEnvironment)!;

        Assert.Equal(Path.Combine(_backups, "RemoteAdminMCPSharp", "20261204-103000_1.2.0-to-1.3.0"), result.Folder);
        Assert.Equal(
            ["install/RemoteAdminMCPSharp.json", "install/RemoteAdminMCPSharp.Local.json", "install/" + Windows, "install/" + Linux],
            result.Manifest.Files.Select(f => f.BackupPath));
        Assert.Equal("{\"local\":1}", File.ReadAllText(Path.Combine(result.Folder, "install", "RemoteAdminMCPSharp.Local.json")));

        var manifest = JsonSerializer.Deserialize<ConfigBackupManifest>(
            File.ReadAllText(Path.Combine(result.Folder, ServiceConfigBackup.ManifestFileName)),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(Path.Combine(_install, Windows), manifest.Files[2].OriginalPath);
        Assert.Equal("1.2.0", manifest.FromVersion);
    }

    [Fact]
    public void Custom_inventory_paths_are_followed_including_outside_the_install_folder()
    {
        var external = Path.Combine(_root, "elsewhere", "linux.json");
        Write(Main, Inventories(Path.Combine("inv", "win.json"), external));
        Write(Path.Combine("inv", "win.json"), "{\"win\":2}");
        Write(external, "{\"lin\":2}");
        Write(Windows, "{\"unused default\":true}");

        var result = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment)!;

        var paths = result.Manifest.Files.Select(f => f.BackupPath).ToList();
        Assert.Contains("install/inv/win.json", paths);
        Assert.Contains("external/1/linux.json", paths);
        Assert.DoesNotContain("install/" + Windows, paths);
        Assert.Equal("{\"lin\":2}", File.ReadAllText(Path.Combine(result.Folder, "external", "1", "linux.json")));
    }

    [Fact]
    public void Files_with_the_same_name_in_different_places_do_not_collide()
    {
        var a = Path.Combine(_root, "a", "servers.json");
        var b = Path.Combine(_root, "b", "servers.json");
        Write(Main, Inventories(a, b));
        Write(a, "{\"a\":1}");
        Write(b, "{\"b\":1}");

        var result = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment)!;

        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(result.Folder, "external", "1", "servers.json")));
        Assert.Equal("{\"b\":1}", File.ReadAllText(Path.Combine(result.Folder, "external", "2", "servers.json")));
    }

    [Fact]
    public void Repeated_updates_each_get_their_own_folder()
    {
        Write(Main, Inventories(Windows, Linux));

        var first = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment)!;
        Write(Main, "{\"changed\":true}");
        var second = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment)!;

        Assert.NotEqual(first.Folder, second.Folder);
        Assert.EndsWith("-2", second.Folder);
        Assert.Contains("WindowsInventoryPath", File.ReadAllText(Path.Combine(first.Folder, "install", Main)));
        Assert.Equal("{\"changed\":true}", File.ReadAllText(Path.Combine(second.Folder, "install", Main)));
    }

    [Fact]
    public void A_first_install_with_nothing_to_back_up_creates_no_folder()
    {
        Assert.Null(ServiceConfigBackup.Create(_service, _backups, null, "1.3.0", Now, NoEnvironment));
        Assert.False(Directory.Exists(_backups));
    }

    [Fact]
    public void An_unreadable_main_configuration_is_still_backed_up_and_the_gap_recorded()
    {
        Write(Main, "{ broken");
        Write(Windows, "{}");

        var result = ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment)!;

        Assert.Contains("install/" + Main, result.Manifest.Files.Select(f => f.BackupPath));
        Assert.Contains("install/" + Windows, result.Manifest.Files.Select(f => f.BackupPath));
        Assert.NotEmpty(result.Manifest.Warnings);
    }

    [Fact]
    public void A_file_that_cannot_be_copied_fails_the_backup_and_leaves_no_partial_set()
    {
        Write(Main, Inventories(Windows, Linux));
        Write(Windows, "{}");
        // A file standing where the service's backup folder must go makes every copy fail.
        Directory.CreateDirectory(_backups);
        File.WriteAllText(Path.Combine(_backups, "RemoteAdminMCPSharp"), "in the way");

        var ex = Assert.ThrowsAny<IOException>(() =>
            ServiceConfigBackup.Create(_service, _backups, "1.2.0", "1.3.0", Now, NoEnvironment));

        Assert.Contains("stopped before any file was changed", ex.Message);
    }

    // ---- through DownloadService, the path an update takes ----

    [Fact]
    public async Task An_update_backs_up_into_a_folder_and_leaves_no_loose_bak_files()
    {
        Write(Main, Inventories(Windows, Linux));
        Write(Windows, "{\"hosts\":[\"before\"]}");
        var before = File.ReadAllText(Path.Combine(_install, Main));

        var (download, logs) = NewDownloadService(ReleaseZip(newDefaultConfig: "{\"Server\":{\"Port\":1},\"New\":true}"));
        await download.InstallAsync(_service, Asset(), "1.3.0");

        var set = Assert.Single(Directory.GetDirectories(Path.Combine(_backups, "RemoteAdminMCPSharp")));
        Assert.Equal(before, File.ReadAllText(Path.Combine(set, "install", Main)));
        Assert.Equal("{\"hosts\":[\"before\"]}", File.ReadAllText(Path.Combine(set, "install", Windows)));
        Assert.Empty(Directory.GetFiles(_install, "*.bak-*"));

        var merged = File.ReadAllText(Path.Combine(_install, Main));
        Assert.Contains("\"New\"", merged);
        Assert.Contains("5799", merged);
        Assert.Contains(logs.Snapshot("RemoteAdminMCPSharp"), l => l.Text.Contains(set, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_backup_stops_the_update_before_anything_is_overwritten()
    {
        Write(Main, Inventories(Windows, Linux));
        var before = File.ReadAllText(Path.Combine(_install, Main));
        Directory.CreateDirectory(_backups);
        File.WriteAllText(Path.Combine(_backups, "RemoteAdminMCPSharp"), "in the way");

        var (download, _) = NewDownloadService(ReleaseZip(newDefaultConfig: "{\"New\":true}"));
        await Assert.ThrowsAnyAsync<IOException>(() => download.InstallAsync(_service, Asset(), "1.3.0"));

        Assert.Equal(before, File.ReadAllText(Path.Combine(_install, Main)));
        Assert.False(File.Exists(_service.ExecutablePath));
        Assert.Equal("1.2.0", _service.InstalledVersion);
    }

    private static ReleaseAsset Asset() => new("RemoteAdminMCPSharp-test.zip", "https://example.test/remoteadmin.zip", 1);

    private byte[] ReleaseZip(string newDefaultConfig)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }

            Add(_service.Catalog.ExecutableFileName(), "binary");
            Add(Main, newDefaultConfig);
            Add("remote_admin_windows_servers.example.json", "{}");
        }

        return buffer.ToArray();
    }

    private (DownloadService Service, LogStore Logs) NewDownloadService(byte[] zip)
    {
        var logs = new LogStore();
        var service = new DownloadService(
            new ZipHttpClientFactory(zip),
            new ConfigMergeService(),
            new InstalledManifestStore(),
            new StoppedProcessHost(),
            logs,
            new Paths(Path.Combine(_root, "data")),
            NullLogger<DownloadService>.Instance);
        return (service, logs);
    }

    private sealed class ZipHttpClientFactory(byte[] zip) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(zip));

        private sealed class Handler(byte[] zip) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) });
        }
    }

    private sealed class StoppedProcessHost : IServiceProcessHost
    {
        public event Action<ManagedService>? StateChanged { add { } remove { } }
        public Task StartAsync(ManagedService service, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(ManagedService service, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAllAsync() => Task.CompletedTask;
        public bool IsRunning(string serviceName) => false;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Paths(string data) : IAppPaths
    {
        public string SettingsDirectory => data;
        public string DataDirectory => data;
        public string DownloadsDirectory => Path.Combine(data, "downloads");
        public string DefaultServersDirectory => Path.Combine(data, "servers");
        public string EnsureDirectory(string path) => Directory.CreateDirectory(path).FullName;
    }
}
