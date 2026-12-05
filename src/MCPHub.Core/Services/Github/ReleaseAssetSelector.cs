using System.Runtime.InteropServices;
using MCPHub.Core.Catalog;
using MCPHub.Core.Models;

namespace MCPHub.Core.Services.Github;

/// <summary>Pure helpers for picking the correct release asset for an OS + publish flavour.</summary>
public static class ReleaseAssetSelector
{
    public static string OsToken(bool isWindows) => isWindows ? "win" : "linux";

    public static string FlavorToken(PublishFlavor flavor)
        => flavor == PublishFlavor.SelfContained ? "self-contained" : "framework-dependent";

    /// <summary>
    /// Finds the asset named by <see cref="ServiceCatalogEntry.AssetFileName"/> (by default
    /// <c>{Name}-{os}-x64-{flavor}-v{version}.zip</c>) in the release, falling back to
    /// <see cref="ServiceCatalogEntry.LegacyAssetFileName"/> for releases published before a rename.
    /// </summary>
    public static ReleaseAsset? Select(ServiceCatalogEntry entry, ReleaseInfo release, PublishFlavor flavor, bool isWindows)
    {
        var os = OsToken(isWindows);
        var flavorToken = FlavorToken(flavor);
        return Find(release, entry.AssetFileName(os, flavorToken, release.Version))
               ?? (entry.LegacyAssetFileName is { } legacy ? Find(release, legacy(os, flavorToken, release.Version)) : null);
    }

    private static ReleaseAsset? Find(ReleaseInfo release, string name)
        => release.Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Convenience overload using the current OS.</summary>
    public static ReleaseAsset? Select(ServiceCatalogEntry entry, ReleaseInfo release, PublishFlavor flavor)
        => Select(entry, release, flavor, RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
}
