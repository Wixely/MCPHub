using System.Globalization;
using MCPHub.Core.Routing;
using MCPHub.Core.Settings;

namespace MCPHub.Server;

/// <summary>
/// What this container's environment decides: the listeners it was asked to serve, and the
/// administration switch when one was given. Written over the stored settings at every start, and
/// again after anything rewrites them while the hub runs.
/// </summary>
internal sealed class ServerDeployment(ServerOptions options, ISettingsStore settings, RouterStore routes) : IHubDeployment
{
    public string Head => "container";

    public IReadOnlyList<DeploymentPin> Pins
    {
        get
        {
            var pins = new List<DeploymentPin>();
            if (options.Proxy)
            {
                pins.Add(new DeploymentPin(
                    DeploymentSettings.ProxyListener,
                    $"{options.BindAddress}:{options.Port.ToString(CultureInfo.InvariantCulture)}, started with the container",
                    $"{ServerOptions.BindVariable} / {ServerOptions.PortVariable}"));
            }

            if (options.Router)
            {
                pins.Add(new DeploymentPin(
                    DeploymentSettings.RouterListener,
                    $"{options.RouterBindAddress}:{options.RouterPort.ToString(CultureInfo.InvariantCulture)}, started with the container",
                    $"{ServerOptions.RouterBindVariable} / {ServerOptions.RouterPortVariable}"));
            }

            if (options.Administration is { } administration)
            {
                pins.Add(new DeploymentPin(
                    DeploymentSettings.Administration,
                    administration ? "on" : "off",
                    $"{ServerOptions.AdministrationVariable}={(administration ? "true" : "false")}"));
            }

            return pins;
        }
    }

    public void Reapply()
    {
        if (options.Administration is { } administration)
        {
            settings.Current.AdministrationEnabled = administration;
        }

        if (options.Proxy)
        {
            // The listener is the deployment's, not the stored setting's: a port chosen on somebody's
            // desktop and carried in on a mounted config would leave the container's published port
            // pointing at nothing.
            settings.Current.ProxyBindAddress = options.BindAddress;
            settings.Current.ProxyPort = options.Port;
            settings.Current.StartProxyOnLaunch = true;
        }

        // A router document that failed to load is the lifetime's to report; nothing is written over it.
        if (options.Router && routes.LoadError is null)
        {
            routes.Configure(options.RouterBindAddress, options.RouterPort, startOnLaunch: true);
        }
    }
}
