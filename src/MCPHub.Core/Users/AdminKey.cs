using System.Security.Cryptography;
using System.Text;
using MCPHub.Proxy;

namespace MCPHub.Core.Users;

/// <summary>
/// A key the deployment defines (<c>MCPHUB_ADMIN_KEY</c>, or <c>MCPHUB_ADMIN_KEY_FILE</c> for a
/// mounted secret) that reaches the proxy as administrator: every tool, regardless of grants, and the
/// <c>users__</c> / <c>permissions__</c> tools whether or not administration is switched on.
///
/// <para>It is the way into a fresh container — the first user and its grants have to be made by
/// someone — and a way back in when every user key is lost. It is not a user: it has no grants to edit,
/// cannot be suspended or rotated through the tools, and is changed by changing the deployment.</para>
///
/// <para>What it does <em>not</em> bypass is what the deployment allows anyone at all: the
/// <c>MCPHUB_AGENT_MANAGEMENT_*</c> and <c>MCPHUB_RECIPES_*</c> switches still decide whether those
/// tools exist. Those describe the hub, not the caller.</para>
/// </summary>
public sealed class AdminKey
{
    public const string Variable = "MCPHUB_ADMIN_KEY";
    public const string FileVariable = "MCPHUB_ADMIN_KEY_FILE";

    /// <summary>
    /// The identity a caller presenting the admin key is resolved to. Reserved: a user document naming a
    /// user with this id is refused, so no user can inherit administrator by its id.
    /// </summary>
    public const string TenantId = "mcphub-admin-key";

    /// <summary>Shortest key accepted. A guessable administrator key is worse than none.</summary>
    public const int MinimumLength = 24;

    /// <summary>No admin key: the hub behaves exactly as it did before there was one.</summary>
    public static readonly AdminKey None = new(null);

    private readonly byte[]? _hash;

    private AdminKey(string? key)
    {
        _hash = key is null ? null : SHA256.HashData(Encoding.UTF8.GetBytes(key));
        IsShort = key is not null && key.Length < MinimumLength;
    }

    public bool IsConfigured => _hash is not null;

    /// <summary>
    /// A key under <see cref="MinimumLength"/>, accepted only because the hub runs in the Development
    /// environment (a debug session). Startup says so.
    /// </summary>
    public bool IsShort { get; }

    /// <summary>Whether this tenant authenticated with the admin key.</summary>
    public static bool IsAdmin(TenantContext tenant) =>
        string.Equals(tenant.TenantId, TenantId, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="presented"/> is the admin key, compared in fixed time.</summary>
    public bool Matches(string? presented)
    {
        if (_hash is null || string.IsNullOrEmpty(presented))
            return false;
        return CryptographicOperations.FixedTimeEquals(_hash, SHA256.HashData(Encoding.UTF8.GetBytes(presented.Trim())));
    }

    /// <summary>
    /// Reads the key from the environment. Throws <see cref="ArgumentException"/> for a configuration that
    /// cannot have meant what it says — both variables set, a file that is not there, or a short key —
    /// so a deployment that asked for an admin key never starts without the one it asked for.
    /// </summary>
    public static AdminKey FromEnvironment(Func<string, string?>? environment = null, Func<string, string>? readFile = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        readFile ??= File.ReadAllText;

        var direct = environment(Variable);
        var file = environment(FileVariable);
        var hasDirect = !string.IsNullOrWhiteSpace(direct);
        var hasFile = !string.IsNullOrWhiteSpace(file);

        if (hasDirect && hasFile)
            throw new ArgumentException($"Set {Variable} or {FileVariable}, not both.");
        if (!hasDirect && !hasFile)
            return None;

        string key;
        if (hasFile)
        {
            try
            {
                key = readFile(file!.Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ArgumentException($"{FileVariable} names {file}, which could not be read: {ex.Message}");
            }
        }
        else
        {
            key = direct!;
        }

        key = key.Trim();
        if (key.Length == 0)
            throw new ArgumentException($"{FileVariable} names {file}, which is empty.");
        if (key.Length < MinimumLength && !IsDevelopment(environment))
            throw new ArgumentException(
                $"The admin key from {(hasFile ? FileVariable : Variable)} is {key.Length} characters; it needs at least {MinimumLength}. " +
                "Generate one with e.g. `openssl rand -base64 32`.");

        return new AdminKey(key);
    }

    /// <summary>A debug session (DOTNET_ENVIRONMENT or ASPNETCORE_ENVIRONMENT = Development) may use a short key.</summary>
    private static bool IsDevelopment(Func<string, string?> environment) =>
        string.Equals(environment("DOTNET_ENVIRONMENT") ?? environment("ASPNETCORE_ENVIRONMENT"),
            "Development", StringComparison.OrdinalIgnoreCase);
}
