using System.Text.Json;
using System.Text.Json.Serialization;
using MCPHub.Core.Catalog;
using MCPHub.Core.Models;

namespace MCPHub.Core.Services;

/// <summary>One file in a backup set: where it was, and where its copy is inside the set.</summary>
/// <param name="OriginalPath">Absolute path the file was copied from — where a restore puts it back.</param>
/// <param name="BackupPath">Path of the copy, relative to the backup folder.</param>
public sealed record ConfigBackupFile(string OriginalPath, string BackupPath);

/// <summary>The contents of <c>manifest.json</c> in a backup folder.</summary>
public sealed record ConfigBackupManifest
{
    public string Service { get; init; } = string.Empty;
    public string? FromVersion { get; init; }
    public string ToVersion { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public string InstallFolder { get; init; } = string.Empty;
    public ConfigBackupFile[] Files { get; init; } = [];

    /// <summary>Config files whose location could not be worked out, so were backed up from their default place if at all.</summary>
    public string[] Warnings { get; init; } = [];
}

/// <summary>A completed backup set.</summary>
public sealed record ConfigBackupResult(string Folder, ConfigBackupManifest Manifest);

/// <summary>
/// Copies every configuration file a service uses into a folder of its own before an update touches
/// any of them — the main configuration, its <c>.{Environment}</c> and <c>.Local</c> overrides, and
/// secondary files such as RemoteAdmin's inventories wherever its main configuration puts them.
///
/// <para>Each update gets <c>{root}/{Service}/{yyyyMMdd-HHmmss}_{from}-to-{to}/</c>, kept apart from the
/// executables and live configuration. Files from the install folder keep their relative path under
/// <c>install/</c>; files from anywhere else go under <c>external/{n}/</c>, so two files with the same
/// name never collide. <c>manifest.json</c> records every original path, which is what a restore needs.</para>
///
/// <para>All or nothing: if any file that exists cannot be copied, the partial set is removed and the
/// call throws, so the update stops before it overwrites anything.</para>
/// </summary>
public static class ServiceConfigBackup
{
    /// <summary>Name of the folder, under MCPHub's data folder, that holds every backup set.</summary>
    public const string FolderName = "config-backups";

    /// <summary>The manifest file written into each backup set.</summary>
    public const string ManifestFileName = "manifest.json";

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Every existing configuration file of <paramref name="service"/>, primary first, plus why any
    /// could not be located.
    /// </summary>
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Warnings) FindConfigFiles(
        ManagedService service, Func<string, string?>? environment = null)
    {
        var files = new List<string>();
        var warnings = new List<string>();
        void Add(string path)
        {
            var full = Path.GetFullPath(path);
            if (File.Exists(full) && !files.Contains(full, StringComparer.OrdinalIgnoreCase))
                files.Add(full);
        }

        var catalog = service.Catalog;
        Add(service.ConfigPath);
        foreach (var overrideFile in ServiceConfigLocator.ExistingOverrideFiles(catalog, service.InstallFolder, environment))
            Add(overrideFile);

        foreach (var location in ServiceConfigLocator.Locate(catalog, service.InstallFolder, environment).Where(l => !l.IsPrimary))
        {
            if (location.Path is not null)
            {
                Add(location.Path);
                continue;
            }

            // Unlocatable (typically an unreadable main configuration): keep the default-named file if
            // there is one, and say so in the manifest rather than pretending the set is complete.
            warnings.Add($"{location.FileName}: {location.Problem}");
            Add(Path.Combine(service.InstallFolder, location.FileName));
        }

        return (files, warnings);
    }

    /// <summary>
    /// Backs up every configuration file of <paramref name="service"/>. Returns <see langword="null"/>
    /// when it has none yet (a first install), and creates no folder in that case.
    /// </summary>
    /// <exception cref="IOException">A file could not be copied; nothing is left behind.</exception>
    public static ConfigBackupResult? Create(
        ManagedService service, string backupsRoot, string? fromVersion, string toVersion,
        DateTimeOffset now, Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        var (files, warnings) = FindConfigFiles(service, environment);
        if (files.Count == 0)
            return null;

        var installFolder = Path.GetFullPath(service.InstallFolder);
        var serviceRoot = Path.Combine(backupsRoot, service.Catalog.Name);
        var folder = UniqueFolder(serviceRoot, $"{now:yyyyMMdd-HHmmss}_{Token(fromVersion ?? "unknown")}-to-{Token(toVersion)}");

        var entries = new List<ConfigBackupFile>(files.Count);
        var external = 0;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var file in files)
            {
                var relative = IsInside(installFolder, file)
                    ? Path.Combine("install", Path.GetRelativePath(installFolder, file))
                    : Path.Combine("external", (++external).ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(file));
                var destination = Path.Combine(folder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: false);
                entries.Add(new ConfigBackupFile(file, relative.Replace('\\', '/')));
            }

            var manifest = new ConfigBackupManifest
            {
                Service = service.Catalog.Name,
                FromVersion = fromVersion,
                ToVersion = toVersion,
                CreatedAt = now,
                InstallFolder = installFolder,
                Files = [.. entries],
                Warnings = [.. warnings],
            };
            File.WriteAllText(Path.Combine(folder, ManifestFileName), JsonSerializer.Serialize(manifest, ManifestJson));
            return new ConfigBackupResult(folder, manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(folder);
            var failed = files.Count > entries.Count ? files[entries.Count] : folder;
            throw new IOException(
                $"Could not back up {failed} to {folder}: {ex.Message} The update was stopped before any file was changed.", ex);
        }
    }

    private static string UniqueFolder(string root, string name)
    {
        var candidate = Path.Combine(root, name);
        for (var n = 2; Directory.Exists(candidate) || File.Exists(candidate); n++)
            candidate = Path.Combine(root, $"{name}-{n}");
        return candidate;
    }

    /// <summary>A version as a safe folder-name fragment.</summary>
    private static string Token(string version)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(version.TrimStart('v', 'V').Select(c => invalid.Contains(c) || c is '/' or '\\' ? '_' : c).ToArray());
        return cleaned.Length == 0 ? "unknown" : cleaned;
    }

    private static bool IsInside(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { /* best effort */ }
    }
}
