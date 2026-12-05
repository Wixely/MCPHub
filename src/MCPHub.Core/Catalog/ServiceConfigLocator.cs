using System.Text.Json;

namespace MCPHub.Core.Catalog;

/// <summary>
/// A config file a product reads beside its main configuration, e.g. one of RemoteAdmin's host
/// inventories.
/// </summary>
/// <param name="DefaultFileName">The name the product uses when nothing says otherwise.</param>
/// <param name="PathSetting">
/// The main-configuration setting that chooses the file, in configuration-key form
/// (<c>RemoteAdmin:WindowsInventoryPath</c>); <see langword="null"/> when the location is fixed.
/// </param>
public sealed record ExtraConfigFile(string DefaultFileName, string? PathSetting = null);

/// <summary>Where one of a service's config files is, as its main configuration says right now.</summary>
/// <param name="FileName">The entry's stable name: the product's default file name for it.</param>
/// <param name="IsPrimary">True for the service's own <c>{Name}.json</c>.</param>
/// <param name="Path">The file the service will actually read; <see langword="null"/> when it cannot be worked out.</param>
/// <param name="Source">Why it is that path, e.g. "RemoteAdmin:WindowsInventoryPath in RemoteAdminMCPSharp.json".</param>
/// <param name="Problem">Why the path could not be worked out; <see langword="null"/> when it could.</param>
public sealed record ConfigFileLocation(string FileName, bool IsPrimary, string? Path, string Source, string? Problem = null);

/// <summary>
/// Works out which files a service's config entries refer to, by reading its main configuration the
/// way the service does — so the Config menu and update backups follow a renamed or relocated file
/// rather than a hardcoded name.
///
/// <para>The layering mirrors the MCPSharp servers' <c>Program.cs</c>: <c>{Name}.json</c>, then
/// <c>{Name}.{Environment}.json</c>, then <c>{Name}.Local.json</c>, then environment variables (plain,
/// then with the product's prefix), each overriding the last. A relative path is relative to the
/// executable's folder, the servers' content root. Nothing is cached: every call reads the files
/// again, so an edit to the main configuration takes effect on the next click.</para>
///
/// <para>The <c>appsettings*.json</c> layers the servers also read are left out on purpose. Every
/// product shares one install folder, so an <c>appsettings.json</c> there is not this product's.</para>
/// </summary>
public static class ServiceConfigLocator
{
    /// <summary>Every config file for the service, primary first.</summary>
    public static IReadOnlyList<ConfigFileLocation> Locate(
        ServiceCatalogEntry entry, string installFolder, Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        environment ??= Environment.GetEnvironmentVariable;

        var primary = new ConfigFileLocation(
            entry.ConfigFileName, IsPrimary: true, Path.Combine(installFolder, entry.ConfigFileName), "Main configuration");
        if (entry.ExtraConfigFiles.Count == 0)
            return [primary];

        var layers = ReadLayers(entry, installFolder, environment, out var layerProblem);
        var result = new List<ConfigFileLocation>(entry.ExtraConfigFiles.Count + 1) { primary };
        foreach (var extra in entry.ExtraConfigFiles)
            result.Add(LocateExtra(entry, installFolder, extra, layers, layerProblem, environment));
        return result;
    }

    /// <summary>The one entry named <paramref name="fileName"/>, or <see langword="null"/> when the service has no such entry.</summary>
    public static ConfigFileLocation? Locate(
        ServiceCatalogEntry entry, string installFolder, string fileName, Func<string, string?>? environment = null)
        => Locate(entry, installFolder, environment)
            .FirstOrDefault(l => string.Equals(l.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The layered override files beside the main configuration that exist right now
    /// (<c>{Name}.{Environment}.json</c>, <c>{Name}.Local.json</c>).
    /// </summary>
    public static IReadOnlyList<string> ExistingOverrideFiles(
        ServiceCatalogEntry entry, string installFolder, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        return OverrideFileNames(entry, environment)
            .Select(name => FindFile(installFolder, name))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static ConfigFileLocation LocateExtra(
        ServiceCatalogEntry entry, string installFolder, ExtraConfigFile extra,
        IReadOnlyList<(string File, JsonElement Root)> layers, string? layerProblem, Func<string, string?> environment)
    {
        var defaultPath = Path.Combine(installFolder, extra.DefaultFileName);
        if (extra.PathSetting is null)
            return new ConfigFileLocation(extra.DefaultFileName, false, defaultPath, "Fixed location");

        if (layerProblem is not null)
            return new ConfigFileLocation(extra.DefaultFileName, false, null, extra.PathSetting, layerProblem);

        string? configured = null;
        string? source = null;
        foreach (var (file, root) in layers)
        {
            if (!TryGetSetting(root, extra.PathSetting, out var value))
                continue;

            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                    // The servers' binder leaves the default in place for a null, so this layer says nothing.
                    continue;
                case JsonValueKind.String:
                    configured = value.GetString();
                    source = $"{extra.PathSetting} in {Path.GetFileName(file)}";
                    break;
                default:
                    return new ConfigFileLocation(extra.DefaultFileName, false, null, extra.PathSetting,
                        $"{extra.PathSetting} in {Path.GetFileName(file)} is a {value.ValueKind.ToString().ToLowerInvariant()}, not a file path.");
            }
        }

        var envKey = extra.PathSetting.Replace(":", "__", StringComparison.Ordinal);
        foreach (var variable in new[] { envKey, entry.EnvPrefix + envKey })
        {
            if (environment(variable) is { } fromEnv)
            {
                configured = fromEnv;
                source = $"environment variable {variable}";
            }
        }

        if (configured is null)
            return new ConfigFileLocation(extra.DefaultFileName, false, defaultPath, $"{extra.PathSetting} not set; the default");

        if (string.IsNullOrWhiteSpace(configured))
            return new ConfigFileLocation(extra.DefaultFileName, false, null, source!,
                $"{source} is empty, so {entry.DisplayName} has no file to read. Set it to a file name or remove it.");

        try
        {
            var full = Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(installFolder, configured));
            return new ConfigFileLocation(extra.DefaultFileName, false, full, source!);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ConfigFileLocation(extra.DefaultFileName, false, null, source!,
                $"{source} is not a usable path ('{configured}'): {ex.Message}");
        }
    }

    private static List<(string File, JsonElement Root)> ReadLayers(
        ServiceCatalogEntry entry, string installFolder, Func<string, string?> environment, out string? problem)
    {
        problem = null;
        var layers = new List<(string, JsonElement)>();

        var main = FindFile(installFolder, entry.ConfigFileName);
        if (main is null)
        {
            problem = $"The main configuration ({entry.ConfigFileName}) is not in {installFolder}, so where this file " +
                      "lives cannot be read from it. Reinstall the service to restore it.";
            return layers;
        }

        foreach (var file in new[] { main }.Concat(ExistingOverrideFiles(entry, installFolder, environment)))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
                layers.Add((file, doc.RootElement.Clone()));
            }
            catch (JsonException ex)
            {
                problem = $"{Path.GetFileName(file)} is not valid JSON ({ex.Message}), so where this file lives cannot be " +
                          "read from it. Fix it first.";
                return [];
            }
            catch (IOException ex)
            {
                problem = $"{Path.GetFileName(file)} could not be read: {ex.Message}";
                return [];
            }
            catch (UnauthorizedAccessException ex)
            {
                problem = $"{Path.GetFileName(file)} could not be read: {ex.Message}";
                return [];
            }
        }

        return layers;
    }

    private static IEnumerable<string> OverrideFileNames(ServiceCatalogEntry entry, Func<string, string?> environment)
    {
        var stem = Path.GetFileNameWithoutExtension(entry.ConfigFileName);
        var extension = Path.GetExtension(entry.ConfigFileName);
        var environmentName = environment("DOTNET_ENVIRONMENT") is { Length: > 0 } dotnet ? dotnet
            : environment("ASPNETCORE_ENVIRONMENT") is { Length: > 0 } aspnet ? aspnet
            : "Production";
        yield return $"{stem}.{environmentName}{extension}";
        yield return $"{stem}.Local{extension}";
    }

    /// <summary>The servers find their config files case-insensitively, so this does too.</summary>
    private static string? FindFile(string folder, string fileName)
    {
        var exact = Path.Combine(folder, fileName);
        if (File.Exists(exact))
            return exact;
        if (!Directory.Exists(folder))
            return null;

        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(p => string.Equals(Path.GetFileName(p), fileName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Walks a <c>Section:Key</c> path case-insensitively, as configuration keys are.</summary>
    private static bool TryGetSetting(JsonElement root, string setting, out JsonElement value)
    {
        value = root;
        foreach (var part in setting.Split(':'))
        {
            if (value.ValueKind != JsonValueKind.Object)
                return false;

            var found = false;
            foreach (var property in value.EnumerateObject())
            {
                if (string.Equals(property.Name, part, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    found = true;
                }
            }

            if (!found)
                return false;
        }

        return true;
    }
}
