using MCPHub.Core.Permissions;
using MCPHub.Core.Users;
using MCPHub.Proxy;

namespace MCPHub.Core.Administration;

/// <summary>Names shared by the <c>hub__*</c> tools and what governs them.</summary>
public static class HubAdmin
{
    /// <summary>Namespace key: the tools appear as <c>hub__*</c>.</summary>
    public const string ProviderKey = "hub";

    /// <summary>The grant that covers every one of them.</summary>
    public const string WholeGrant = ProviderKey + PermissionsConfigurationRules.ServerWildcardSuffix;
}

/// <summary>
/// Who gets the <c>hub__*</c> tools: the deployment's admin key, and users granted them <em>by name</em>.
///
/// <para>These tools read and write service configuration files, read logs, and restore whole archives
/// of settings — config files hold connection strings and tokens, and an archive import replaces users
/// and grants. So unlike every other tool, the widest grant (<c>*</c>) does not reach them, and neither
/// does letting unauthenticated callers in: an operator who gives an agent "everything" so it can use
/// a server has not thereby handed it the hub. A user needs <c>hub__*</c> or a <c>hub__</c> tool written
/// into its grants.</para>
///
/// <para>Stacked with <see cref="AdministrationPolicy"/> (the administration switch) and
/// <see cref="PermissionsToolAuthorization"/> (the grant itself) through the composite, so all three
/// have to agree; this one adds only the "explicitly" part.</para>
/// </summary>
public sealed class HubAdministrationPolicy : IToolAuthorization, IToolAuthorizationDiagnostics
{
    /// <summary>The caller holds no grant naming the hub__ tools.</summary>
    public const string ExplicitGrantCode = "hub_admin.explicit_grant_required";

    private readonly IUserDirectory _users;
    private readonly IPermissionsConfigurationSource _permissions;

    public HubAdministrationPolicy(IUserDirectory users, IPermissionsConfigurationSource permissions)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(permissions);
        _users = users;
        _permissions = permissions;
    }

    /// <inheritdoc />
    public bool IsToolVisible(TenantContext tenant, string serverKey, string exposedToolName) =>
        IsAllowed(tenant, serverKey, exposedToolName);

    /// <inheritdoc />
    public bool IsCallAllowed(TenantContext tenant, string serverKey, string exposedToolName) =>
        IsAllowed(tenant, serverKey, exposedToolName);

    /// <inheritdoc />
    public ToolDenial? Explain(TenantContext tenant, string serverKey, string exposedToolName) =>
        IsAllowed(tenant, serverKey, exposedToolName)
            ? null
            : new ToolDenial
            {
                Code = ExplicitGrantCode,
                Reason = "The hub__ tools read configuration files and logs and restore settings, so they are "
                         + "given only to the admin key and to users granted them by name. '*' does not include "
                         + "them, and neither does letting callers in without a key.",
                Remedy = $"Grant '{HubAdmin.WholeGrant}' (or the tool by name) to the user, or sign in with the admin key.",
            };

    private bool IsAllowed(TenantContext tenant, string serverKey, string exposedToolName)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (!string.Equals(serverKey, HubAdmin.ProviderKey, StringComparison.Ordinal) || AdminKey.IsAdmin(tenant))
        {
            return true;
        }

        var user = _users.Snapshot.Users.FirstOrDefault(u => string.Equals(u.Id, tenant.TenantId, StringComparison.Ordinal));
        if (user is null || !user.Enabled || _permissions.GrantsFor(user.Id) is not { } grant)
        {
            return false;
        }

        return (grant.Tools ?? []).Any(pattern =>
            string.Equals(pattern, HubAdmin.WholeGrant, StringComparison.Ordinal)
            || string.Equals(pattern, exposedToolName, StringComparison.Ordinal));
    }
}
