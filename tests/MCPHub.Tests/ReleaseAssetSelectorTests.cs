using MCPHub.Core.Catalog;
using MCPHub.Core.Models;
using MCPHub.Core.Services.Github;
using Xunit;

namespace MCPHub.Tests;

public class ReleaseAssetSelectorTests
{
    private static ReleaseInfo Release(string version, params string[] assetNames) =>
        new(version, "v" + version, null, false,
            assetNames.Select(n => new ReleaseAsset(n, "https://example/" + n, 1)).ToList());

    [Fact]
    public void Selects_windows_self_contained()
    {
        var entry = ServiceCatalog.FindByName("NoteworthyMCPSharp")!;
        var release = Release("1.0.2",
            "NoteworthyMCPSharp-win-x64-self-contained-v1.0.2.zip",
            "NoteworthyMCPSharp-win-x64-framework-dependent-v1.0.2.zip",
            "NoteworthyMCPSharp-linux-x64-self-contained-v1.0.2.zip");

        var asset = ReleaseAssetSelector.Select(entry, release, PublishFlavor.SelfContained, isWindows: true);

        Assert.NotNull(asset);
        Assert.Equal("NoteworthyMCPSharp-win-x64-self-contained-v1.0.2.zip", asset!.Name);
    }

    [Fact]
    public void Selects_linux_framework_dependent()
    {
        var entry = ServiceCatalog.FindByName("SQLMCPSharp")!;
        var release = Release("1.0.2",
            "SQLMCPSharp-win-x64-self-contained-v1.0.2.zip",
            "SQLMCPSharp-linux-x64-framework-dependent-v1.0.2.zip");

        var asset = ReleaseAssetSelector.Select(entry, release, PublishFlavor.FrameworkDependent, isWindows: false);

        Assert.NotNull(asset);
        Assert.Equal("SQLMCPSharp-linux-x64-framework-dependent-v1.0.2.zip", asset!.Name);
    }

    [Theory]
    [InlineData(true, PublishFlavor.SelfContained, "DaggerAgent-net11.0-win-x64-self-contained-v1.17.0.zip")]
    [InlineData(false, PublishFlavor.FrameworkDependent, "DaggerAgent-net11.0-linux-x64-framework-dependent-v1.17.0.zip")]
    public void DaggerAgent_takes_the_net11_build_from_a_release_with_one_per_framework(
        bool isWindows, PublishFlavor flavor, string expected)
    {
        // The asset list DaggerAgent v1.17.0 actually published.
        var release = Release("1.17.0",
            "DaggerAgent-net10.0-linux-x64-framework-dependent-v1.17.0.zip",
            "DaggerAgent-net10.0-linux-x64-self-contained-v1.17.0.zip",
            "DaggerAgent-net10.0-win-x64-framework-dependent-v1.17.0.zip",
            "DaggerAgent-net10.0-win-x64-self-contained-v1.17.0.zip",
            "DaggerAgent-net11.0-linux-x64-framework-dependent-v1.17.0.zip",
            "DaggerAgent-net11.0-linux-x64-self-contained-v1.17.0.zip",
            "DaggerAgent-net11.0-win-x64-framework-dependent-v1.17.0.zip",
            "DaggerAgent-net11.0-win-x64-self-contained-v1.17.0.zip");

        var asset = ReleaseAssetSelector.Select(MCPHub.Core.Agent.DaggerAgent.Catalog, release, flavor, isWindows);

        Assert.Equal(expected, asset?.Name);
    }

    [Fact]
    public void DaggerAgent_falls_back_to_the_old_name_for_a_release_from_before_the_split()
    {
        var release = Release("1.16.0",
            "DaggerAgent-linux-x64-framework-dependent-v1.16.0.zip",
            "DaggerAgent-linux-x64-self-contained-v1.16.0.zip",
            "DaggerAgent-win-x64-framework-dependent-v1.16.0.zip",
            "DaggerAgent-win-x64-self-contained-v1.16.0.zip");

        var asset = ReleaseAssetSelector.Select(
            MCPHub.Core.Agent.DaggerAgent.Catalog, release, PublishFlavor.SelfContained, isWindows: true);

        Assert.Equal("DaggerAgent-win-x64-self-contained-v1.16.0.zip", asset?.Name);
    }

    [Fact]
    public void DaggerAgent_does_not_take_a_net10_build_when_the_net11_one_is_missing()
    {
        var release = Release("1.17.0", "DaggerAgent-net10.0-win-x64-self-contained-v1.17.0.zip");

        var asset = ReleaseAssetSelector.Select(
            MCPHub.Core.Agent.DaggerAgent.Catalog, release, PublishFlavor.SelfContained, isWindows: true);

        Assert.Null(asset);
    }

    [Fact]
    public void Returns_null_when_no_matching_asset()
    {
        var entry = ServiceCatalog.FindByName("GithubMCPSharp")!;
        var release = Release("1.0.2", "GithubMCPSharp-linux-x64-self-contained-v1.0.2.zip");

        var asset = ReleaseAssetSelector.Select(entry, release, PublishFlavor.SelfContained, isWindows: true);

        Assert.Null(asset);
    }
}
