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

/// <summary>The deployment-defined admin key (MCPHUB_ADMIN_KEY / MCPHUB_ADMIN_KEY_FILE).</summary>
public sealed class AdminKeyTests
{
    private const string Key = "admin-key-for-tests-0123456789";

    private static AdminKey From(string? direct = null, string? file = null, Func<string, string>? readFile = null) =>
        AdminKey.FromEnvironment(name => name switch
        {
            AdminKey.Variable => direct,
            AdminKey.FileVariable => file,
            _ => null,
        }, readFile);

    // ---- configuration ----

    [Fact]
    public void No_variable_means_no_admin_key()
    {
        var key = From();

        Assert.False(key.IsConfigured);
        Assert.False(key.Matches(Key));
    }

    [Fact]
    public void The_key_from_the_variable_matches_itself_and_nothing_else()
    {
        var key = From(direct: Key);

        Assert.True(key.IsConfigured);
        Assert.True(key.Matches(Key));
        Assert.False(key.Matches(Key + "x"));
        Assert.False(key.Matches(""));
        Assert.False(key.Matches(null));
    }

    [Fact]
    public void A_secret_file_is_read_and_its_trailing_newline_ignored()
    {
        var key = From(file: "/run/secrets/admin", readFile: _ => Key + "\n");

        Assert.True(key.Matches(Key));
    }

    [Fact]
    public void Both_variables_at_once_are_refused()
    {
        Assert.Throws<ArgumentException>(() => From(direct: Key, file: "/run/secrets/admin", readFile: _ => Key));
    }

    [Fact]
    public void A_secret_file_that_cannot_be_read_is_refused_not_ignored()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => From(file: "/run/secrets/missing", readFile: _ => throw new FileNotFoundException("gone")));

        Assert.Contains(AdminKey.FileVariable, ex.Message);
    }

    [Fact]
    public void A_short_key_is_refused()
    {
        var ex = Assert.Throws<ArgumentException>(() => From(direct: "password"));

        Assert.Contains(AdminKey.MinimumLength.ToString(), ex.Message);
    }

    [Theory]
    [InlineData("DOTNET_ENVIRONMENT")]
    [InlineData("ASPNETCORE_ENVIRONMENT")]
    public void A_short_key_is_allowed_in_Development_and_flagged(string variable)
    {
        var key = AdminKey.FromEnvironment(name => name switch
        {
            AdminKey.Variable => "admin",
            _ when name == variable => "Development",
            _ => null,
        });

        Assert.True(key.IsShort);
        Assert.True(key.Matches("admin"));
        Assert.False(From(direct: Key).IsShort);
    }

    [Fact]
    public void A_short_key_is_still_refused_in_Production()
    {
        Assert.Throws<ArgumentException>(() => AdminKey.FromEnvironment(name => name switch
        {
            AdminKey.Variable => "admin",
            "DOTNET_ENVIRONMENT" => "Production",
            _ => null,
        }));
    }

    [Fact]
    public void An_empty_secret_file_is_refused_even_in_Development()
    {
        Assert.Throws<ArgumentException>(() => AdminKey.FromEnvironment(name => name switch
        {
            AdminKey.FileVariable => "/run/secrets/admin",
            "DOTNET_ENVIRONMENT" => "Development",
            _ => null,
        }, _ => "\n"));
    }

    [Fact]
    public void No_user_may_carry_the_admin_keys_identity()
    {
        var document = new HubUsersConfiguration
        {
            Users = [new HubUser { Id = AdminKey.TenantId, Name = "sneaky", KeyHash = new string('a', 64) }],
        };

        var ex = Assert.Throws<ArgumentException>(() => UserDirectoryRules.Validate(document));

        Assert.Contains("reserved", ex.Message);
    }

    // ---- on a real hub ----

    /// <summary>A hub with keys required, administration off, and the admin key set.</summary>
    private static async Task<(ServiceProvider Provider, ProxyHost Host, TempDir Directory)> StartHubAsync()
    {
        var directory = new TempDir();
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(new FakeAppPaths(directory.Path));
        services.AddSingleton(From(direct: Key));
        HubComposition.ConfigureHub(services);
        var provider = services.BuildServiceProvider();

        var host = provider.GetRequiredService<ProxyHost>();
        await host.StartAsync("127.0.0.1", 0);

        // Require keys, then switch administration off: the state a locked-down deployment is in.
        var settings = provider.GetRequiredService<ISettingsStore>();
        settings.Current.AdministrationEnabled = true;
        await using (var anonymous = await HubClient.ConnectAsync(new Uri(host.EndpointUrl), null, NullLoggerFactory.Instance))
            await anonymous.CallAsync<PermissionsChange>(HubTools.PermissionsSetAllowUnauthenticated, new { allowed = false });
        settings.Current.AdministrationEnabled = false;

        return (provider, host, directory);
    }

    [Fact]
    public async Task The_admin_key_administers_a_hub_whose_administration_is_off_and_whose_keys_are_required()
    {
        var (provider, host, directory) = await StartHubAsync();
        try
        {
            await using var admin = await HubClient.ConnectAsync(new Uri(host.EndpointUrl), Key, NullLoggerFactory.Instance);

            Assert.True(admin.Has(HubTools.UsersCreate));
            Assert.True(admin.Has(HubTools.PermissionsSetGrants));

            // And it can do the bootstrapping a fresh deployment needs: make a user and grant it.
            var issued = await admin.CallAsync<UserKeyIssued>(HubTools.UsersCreate, new { name = "operator" });
            await admin.CallAsync<PermissionsChange>(HubTools.PermissionsSetGrants, new { user = issued.User.Id, tools = new[] { "recipes__*" } });

            // The admin key is nobody in the user list, so nothing done to users can lock it out.
            var users = await admin.CallAsync<UserList>(HubTools.UsersList);
            Assert.DoesNotContain(users.Users, u => u.Id == AdminKey.TenantId);
        }
        finally
        {
            await host.StopAsync();
            await provider.DisposeAsync();
            directory.Dispose();
        }
    }

    [Fact]
    public async Task The_admin_key_does_not_switch_on_features_the_deployment_left_off()
    {
        var (provider, host, directory) = await StartHubAsync();
        try
        {
            await using var admin = await HubClient.ConnectAsync(new Uri(host.EndpointUrl), Key, NullLoggerFactory.Instance);

            // Agent management is off by default: the admin key sees no mcphub__ tool until the deployment allows it.
            Assert.False(admin.Has(HubTools.ListServices));
        }
        finally
        {
            await host.StopAsync();
            await provider.DisposeAsync();
            directory.Dispose();
        }
    }

    [Fact]
    public async Task A_near_miss_of_the_admin_key_is_refused()
    {
        var (provider, host, directory) = await StartHubAsync();
        try
        {
            var ex = await Assert.ThrowsAsync<HubConnectionException>(
                () => HubClient.ConnectAsync(new Uri(host.EndpointUrl), Key + "0", NullLoggerFactory.Instance));

            Assert.True(ex.KeyRejected);
        }
        finally
        {
            await host.StopAsync();
            await provider.DisposeAsync();
            directory.Dispose();
        }
    }

    [Fact]
    public async Task A_hub_with_no_admin_key_gives_the_reserved_identity_nothing()
    {
        var directory = new TempDir();
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(new FakeAppPaths(directory.Path));
        services.AddSingleton(AdminKey.None);
        HubComposition.ConfigureHub(services);
        await using var provider = services.BuildServiceProvider();

        // Nothing resolves to the reserved id without the key, so the only route to it is closed.
        Assert.False(provider.GetRequiredService<AdminKey>().Matches(""));
        Assert.False(provider.GetRequiredService<AdminKey>().Matches(AdminKey.TenantId));
        directory.Dispose();
    }
}
