using System.Security.Claims;
using MCPHub.Core.Users;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace MCPHub.Web.Hub;

/// <summary>Where the hub is. Read once at startup from <c>MCPHUB_URL</c>.</summary>
public sealed record HubConsoleOptions(Uri Endpoint)
{
    public const string UrlVariable = "MCPHUB_URL";
    public const string DefaultUrl = "http://127.0.0.1:5800/mcp";

    public static HubConsoleOptions FromEnvironment(Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        var raw = environment(UrlVariable);
        var value = string.IsNullOrWhiteSpace(raw) ? DefaultUrl : raw.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"{UrlVariable} must be the hub's MCP endpoint, e.g. http://mcphub:5800/mcp (got '{value}').");
        return new HubConsoleOptions(uri);
    }
}

/// <summary>The claims a signed-in operator carries in the (Data Protection-encrypted) auth cookie.</summary>
public static class HubClaims
{
    /// <summary>The hub key the operator signed in with; empty for a hub that lets anyone in.</summary>
    public const string Key = "mcphub:key";

    /// <summary>The key's fingerprint as <c>users__list</c> reports it, to recognise the operator's own user.</summary>
    public const string Fingerprint = "mcphub:fingerprint";

    public static string FingerprintOf(string key) =>
        string.IsNullOrEmpty(key) ? string.Empty : UserKeys.Hash(key.Trim())[..8];
}

/// <summary>
/// The signed-in operator's connection to the hub, one per Blazor circuit. Connects on first use with
/// the key from the operator's cookie, and is dropped with the circuit.
/// </summary>
public sealed class HubSession : IAsyncDisposable
{
    private readonly HubConsoleOptions _options;
    private readonly AuthenticationStateProvider _authentication;
    private readonly ILoggerFactory _loggerFactory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HubClient? _client;

    public HubSession(HubConsoleOptions options, AuthenticationStateProvider authentication, ILoggerFactory loggerFactory)
    {
        _options = options;
        _authentication = authentication;
        _loggerFactory = loggerFactory;
    }

    public Uri Endpoint => _options.Endpoint;

    /// <summary>The operator's key fingerprint, or empty when signed in without a key.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>The live connection, opening it if this circuit has none yet.</summary>
    public async Task<HubClient> GetAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { } existing)
            return existing;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_client is not null)
                return _client;

            var user = (await _authentication.GetAuthenticationStateAsync()).User;
            var key = user.FindFirstValue(HubClaims.Key) ?? string.Empty;
            Fingerprint = user.FindFirstValue(HubClaims.Fingerprint) ?? string.Empty;
            _client = await HubClient.ConnectAsync(_options.Endpoint, key, _loggerFactory, cancellationToken);
            return _client;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Drops the connection so the next call opens a fresh one (after an error, or to re-list tools).</summary>
    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_client is not null)
                await _client.DisposeAsync();
            _client = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
            await _client.DisposeAsync();
        _gate.Dispose();
    }
}
