using MCPHub.Core.Infrastructure;
using MCPHub.Core.Settings;
using MCPHub.Core.Users;
using MCPHub.Hub;
using MCPHub.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// MCPHub without a window: the same hub the desktop composes, hosted by a container's lifetime
// instead of a user's. Everything it serves — the MCP proxy, the Model Router, identity,
// permissions and the management tools — is HubComposition's; this file supplies only what a
// container decides for itself, which is which listeners come up and where.
try
{
    if (args.Contains("--build-info", StringComparer.Ordinal))
    {
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
        {
            version = typeof(ServerOptions).Assembly.GetName().Version?.ToString(),
            sourceRevision = Environment.GetEnvironmentVariable("APPLICATION_SOURCE_REVISION") ?? "Not recorded",
            buildId = Environment.GetEnvironmentVariable("APPLICATION_BUILD_ID") ?? "Not recorded",
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        }));
        return 0;
    }
    var options = ServerOptions.FromEnvironment();
    if (args.Contains("--healthcheck", StringComparer.Ordinal))
    {
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        foreach (var listener in new[] { (Enabled: options.Proxy, Host: options.BindAddress, Port: options.Port),
            (Enabled: options.Router, Host: options.RouterBindAddress, Port: options.RouterPort) }.Where(x => x.Enabled))
        {
            string address = listener.Host is "0.0.0.0" or "::" or "[::]" ? "127.0.0.1" : listener.Host;
            try { if (!(await probe.GetAsync(new UriBuilder("http", address, listener.Port, "/health/ready").Uri)).IsSuccessStatusCode) return 1; }
            catch (HttpRequestException) { return 1; }
            catch (OperationCanceledException) { return 1; }
        }
        return 0;
    }
    // Read before anything is built: a deployment that asked for an admin key and got it wrong stops here.
    var adminKey = AdminKey.FromEnvironment();

    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory,
    });

    builder.Services.AddSingleton<IAppPaths>(new ContainerPaths());
    builder.Services.AddSingleton(adminKey);
    HubComposition.ConfigureHub(builder.Services);
    builder.Services.AddSingleton(options);
    builder.Services.AddSingleton<IHubDeployment, ServerDeployment>();
    builder.Services.AddHostedService<HubLifetime>();
    builder.Services.AddWindowsService(o => o.ServiceName = "MCPHub");
    builder.Services.AddSystemd();

    using var host = builder.Build();
    if (adminKey.IsConfigured)
        Console.WriteLine($"An admin key is set ({AdminKey.Variable} / {AdminKey.FileVariable}): it reaches the proxy with every tool.");
    if (adminKey.IsShort)
        Console.WriteLine($"WARNING: the admin key is shorter than {AdminKey.MinimumLength} characters. Allowed only because this is the Development environment.");
    await host.RunAsync();
    return 0;
}
catch (Exception ex)
{
    // Nothing of the configuration is quoted: a users document and a permissions document are what
    // this process reads, and neither belongs in a container's logs by accident.
    Console.Error.WriteLine("MCPHub could not start: " + ex.Message);
    return 1;
}
