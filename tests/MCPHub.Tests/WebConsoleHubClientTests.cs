using MCPHub.Core.Infrastructure;
using MCPHub.Core.Permissions;
using MCPHub.Core.Settings;
using MCPHub.Core.Users;
using MCPHub.Hosting;
using MCPHub.Hub;
using MCPHub.Web.Hub;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using FakeAppPaths = MCPHub.Tests.RecipeStoreTests.FakeAppPaths;
using TempDir = MCPHub.Tests.RecipeStoreTests.TempDir;

namespace MCPHub.Tests;

/// <summary>
/// The web console administers a hub only through the hub's MCP endpoint and management tools, as
/// the signed-in user. These run its client against a fully composed hub on a real listener.
/// </summary>
public sealed class WebConsoleHubClientTests : IAsyncLifetime
{
    private readonly TempDir _directory = new();
    private ServiceProvider _provider = default!;
    private ProxyHost _host = default!;
    private Uri _endpoint = default!;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(new FakeAppPaths(_directory.Path));
        HubComposition.ConfigureHub(services);
        _provider = services.BuildServiceProvider();

        // What MCPHUB_ADMINISTRATION_ENABLED=true does in the compose file.
        _provider.GetRequiredService<ISettingsStore>().Current.AdministrationEnabled = true;

        _host = _provider.GetRequiredService<ProxyHost>();
        await _host.StartAsync("127.0.0.1", 0);
        _endpoint = new Uri(_host.EndpointUrl);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        await _provider.DisposeAsync();
        _directory.Dispose();
    }

    private Task<HubClient> ConnectAsync(string? key) =>
        HubClient.ConnectAsync(_endpoint, key, NullLoggerFactory.Instance);

    /// <summary>Bootstraps a hub the way an operator would: an operator user, then keys required.</summary>
    private async Task<string> CreateOperatorAsync(params string[] grants)
    {
        await using var anonymous = await ConnectAsync(key: null);
        var issued = await anonymous.CallAsync<UserKeyIssued>(HubTools.UsersCreate, new { name = "operator" });
        await anonymous.CallAsync<PermissionsChange>(HubTools.PermissionsSetGrants, new { user = issued.User.Id, tools = grants });
        await anonymous.CallAsync<PermissionsChange>(HubTools.PermissionsSetAllowUnauthenticated, new { allowed = false });
        return issued.Key;
    }

    [Fact]
    public async Task An_operator_key_sees_exactly_what_it_is_granted()
    {
        var key = await CreateOperatorAsync("users__*", "permissions__*");

        await using var client = await ConnectAsync(key);

        Assert.True(client.Has(HubTools.UsersCreate));
        Assert.True(client.Has(HubTools.PermissionsSetGrants));
        Assert.False(client.Has(HubTools.ListServices));
        Assert.All(client.Tools, t => Assert.Contains(HubTools.ServerKey(t.Name), new[] { "users", "permissions" }));
    }

    [Fact]
    public async Task The_console_recognises_the_signed_in_user_by_its_key_fingerprint()
    {
        var key = await CreateOperatorAsync("users__*");

        await using var client = await ConnectAsync(key);
        var users = await client.CallAsync<UserList>(HubTools.UsersList);

        var me = Assert.Single(users.Users, u => u.KeyFingerprint == HubClaims.FingerprintOf(key));
        Assert.Equal("operator", me.Name);
    }

    [Fact]
    public async Task Users_and_grants_round_trip_through_the_management_tools()
    {
        var key = await CreateOperatorAsync("users__*", "permissions__*");
        await using var client = await ConnectAsync(key);

        var agent = await client.CallAsync<UserKeyIssued>(HubTools.UsersCreate, new { name = "agent" });
        await client.CallAsync<PermissionsChange>(HubTools.PermissionsSetGrants, new { user = agent.User.Id, tools = new[] { "recipes__*" } });
        await client.CallAsync<UserChange>(HubTools.UsersSetEnabled, new { user = agent.User.Id, enabled = false });

        var grants = await client.CallAsync<PermissionsGrantList>(HubTools.PermissionsListGrants);
        var entry = Assert.Single(grants.Grants, g => g.UserId == agent.User.Id);
        Assert.Equal(["recipes__*"], entry.Tools);
        Assert.False(entry.UserEnabled);

        var status = await client.CallAsync<PermissionsStatus>(HubTools.PermissionsStatus);
        Assert.False(status.AllowUnauthenticated);
        Assert.Equal(2, status.UserCount);
    }

    [Fact]
    public async Task A_hub_refusal_carries_its_code_reason_and_remedy()
    {
        var key = await CreateOperatorAsync("users__*");
        await using var client = await ConnectAsync(key);

        var ex = await Assert.ThrowsAsync<HubToolException>(
            () => client.CallAsync<UserChange>(HubTools.UsersRename, new { user = "nobody", name = "x" }));

        Assert.Equal(UserToolProvider.NoSuchUserCode, ex.Code);
        Assert.False(string.IsNullOrWhiteSpace(ex.Reason));
    }

    [Fact]
    public async Task A_tool_the_user_is_not_offered_says_so_and_how_to_fix_it()
    {
        var key = await CreateOperatorAsync("users__*");
        await using var client = await ConnectAsync(key);

        var ex = await Assert.ThrowsAsync<HubToolException>(() => client.CallTextAsync(HubTools.ListServices));

        Assert.Equal("hub.not_offered", ex.Code);
        Assert.Contains(HubTools.PermissionsExplain, ex.Remedy);
    }

    [Fact]
    public async Task A_key_the_hub_does_not_know_is_refused_at_sign_in()
    {
        await CreateOperatorAsync("users__*");

        var ex = await Assert.ThrowsAsync<HubConnectionException>(() => ConnectAsync("mcphub_not-a-real-key"));

        Assert.True(ex.KeyRejected);
    }

    [Fact]
    public async Task Once_keys_are_required_signing_in_without_one_is_refused()
    {
        await CreateOperatorAsync("users__*");

        var ex = await Assert.ThrowsAsync<HubConnectionException>(() => ConnectAsync(key: null));

        Assert.True(ex.KeyRejected);
    }

    [Fact]
    public async Task A_hub_that_is_not_there_is_reported_as_unreachable_not_as_a_bad_key()
    {
        var closed = new Uri("http://127.0.0.1:1/mcp");

        var ex = await Assert.ThrowsAsync<HubConnectionException>(
            () => HubClient.ConnectAsync(closed, "mcphub_any", NullLoggerFactory.Instance));

        Assert.False(ex.KeyRejected);
        Assert.Contains("Could not reach", ex.Message);
    }

    [Theory]
    [InlineData(null, "http://127.0.0.1:5800/mcp")]
    [InlineData("http://mcphub:5800/mcp", "http://mcphub:5800/mcp")]
    public void The_hub_address_comes_from_MCPHUB_URL(string? value, string expected)
    {
        var options = HubConsoleOptions.FromEnvironment(name => name == HubConsoleOptions.UrlVariable ? value : null);

        Assert.Equal(new Uri(expected), options.Endpoint);
    }

    [Theory]
    [InlineData("mcphub:5800")]
    [InlineData("ftp://mcphub/mcp")]
    public void An_address_that_is_not_an_http_endpoint_is_refused_at_startup(string value)
    {
        Assert.Throws<ArgumentException>(
            () => HubConsoleOptions.FromEnvironment(name => name == HubConsoleOptions.UrlVariable ? value : null));
    }
}
