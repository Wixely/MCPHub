namespace MCPHub.Core.Settings;

/// <summary>
/// One setting the deployment decides rather than the hub's own settings files.
/// </summary>
/// <param name="Setting">Which setting, one of <see cref="DeploymentSettings"/>.</param>
/// <param name="Value">What the deployment set it to, as shown to an operator.</param>
/// <param name="Source">Where that comes from, e.g. <c>MCPHUB_PROXY_PORT=5800</c>.</param>
public sealed record DeploymentPin(string Setting, string Value, string Source);

/// <summary>Names for <see cref="DeploymentPin.Setting"/>.</summary>
public static class DeploymentSettings
{
    /// <summary>The proxy's bind address, port and start-on-launch.</summary>
    public const string ProxyListener = "proxy.listener";

    /// <summary>The Model Router's bind address, port and start-on-launch.</summary>
    public const string RouterListener = "router.listener";

    /// <summary><see cref="MCPHubSettings.AdministrationEnabled"/>.</summary>
    public const string Administration = "administration";
}

/// <summary>
/// What the head running this hub imposes on its settings.
///
/// <para>A container is configured by its environment, and the hub's own files are a volume that may
/// have come from somewhere else — a desktop's archive, an older container. So the container writes its
/// listener and administration choices over the stored ones on every start, and anything that rewrites
/// settings while it runs (an archive import) has to put them back, or the hub would be listening on a
/// port nothing publishes until the next restart.</para>
///
/// <para>The desktop pins nothing: every setting is the user's, on the Settings page.</para>
/// </summary>
public interface IHubDeployment
{
    /// <summary>What kind of head this is: <c>desktop</c> or <c>container</c>.</summary>
    string Head { get; }

    /// <summary>Every setting the deployment decides.</summary>
    IReadOnlyList<DeploymentPin> Pins { get; }

    /// <summary>Writes the pinned values over the stored ones. Does not save.</summary>
    void Reapply();
}

/// <summary>A head that leaves every setting to the hub's settings files.</summary>
public sealed class UnpinnedDeployment : IHubDeployment
{
    public static readonly UnpinnedDeployment Desktop = new();

    public string Head => "desktop";

    public IReadOnlyList<DeploymentPin> Pins => [];

    public void Reapply()
    {
    }
}

/// <summary>Reading pins.</summary>
public static class HubDeploymentExtensions
{
    /// <summary>The pin on <paramref name="setting"/>, or null when the hub decides it.</summary>
    public static DeploymentPin? PinFor(this IHubDeployment deployment, string setting) =>
        deployment.Pins.FirstOrDefault(p => string.Equals(p.Setting, setting, StringComparison.Ordinal));
}
