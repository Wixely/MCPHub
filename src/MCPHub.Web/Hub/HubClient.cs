using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MCPHub.Web.Hub;

/// <summary>
/// A tool call the hub refused or failed, carrying the hub's own explanation. Users and permissions
/// tools answer with <c>{ code, reason, remedy }</c>; everything else with plain text, which becomes
/// the reason under the code <c>hub.failed</c>.
/// </summary>
public sealed class HubToolException(string code, string reason, string? remedy) : Exception(reason)
{
    public string Code { get; } = code;
    public string Reason { get; } = reason;
    public string? Remedy { get; } = remedy;
}

/// <summary>The hub could not be reached, or would not accept the key.</summary>
public sealed class HubConnectionException(string message, bool keyRejected, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>True when the hub answered and refused the key, rather than not answering.</summary>
    public bool KeyRejected { get; } = keyRejected;
}

/// <summary>
/// One MCP session with the hub, as one user. Everything the console does goes through here, over
/// the hub's own <c>/mcp</c> endpoint and its management tools — the same way Banter administers a
/// hub — so the console can do exactly what the hub grants that user, and no more.
/// </summary>
public sealed class HubClient : IAsyncDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The longest one call may take: the hub's own download timeout, plus its wait for the server to settle.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(12);

    private readonly McpClient _client;
    private IReadOnlyList<Tool> _tools = [];

    private HubClient(McpClient client) => _client = client;

    /// <summary>Every tool this user can see, as of the last <see cref="RefreshToolsAsync"/>.</summary>
    public IReadOnlyList<Tool> Tools => _tools;

    /// <summary>Opens a session and lists its tools. A key the hub refuses throws <see cref="HubConnectionException"/>.</summary>
    public static async Task<HubClient> ConnectAsync(
        Uri endpoint, string? key, ILoggerFactory loggerFactory, CancellationToken cancellationToken = default)
    {
        var headers = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(key))
            headers["Authorization"] = "Bearer " + key.Trim();

        McpClient client;
        try
        {
            client = await McpClient.CreateAsync(
                new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = endpoint,
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = headers,
                },
                // An install or update is one tool call that downloads a release, so it can outlast
                // HttpClient's default 100 seconds by a long way while the hub is still working on it.
                new HttpClient { Timeout = CallTimeout },
                loggerFactory,
                ownsHttpClient: true),
                clientOptions: null, loggerFactory, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw Describe(ex, endpoint, keyGiven: headers.Count > 0);
        }

        var hub = new HubClient(client);
        try
        {
            await hub.RefreshToolsAsync(cancellationToken);
            return hub;
        }
        catch
        {
            await hub.DisposeAsync();
            throw;
        }
    }

    /// <summary>Lists this user's tools again — after a grant changes, or a server starts or stops.</summary>
    public async Task<IReadOnlyList<Tool>> RefreshToolsAsync(CancellationToken cancellationToken = default)
    {
        var tools = new List<Tool>();
        string? cursor = null;
        do
        {
            var page = await _client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, cancellationToken);
            tools.AddRange(page.Tools);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        _tools = tools.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        return _tools;
    }

    /// <summary>Whether this user was offered <paramref name="tool"/> when tools were last listed.</summary>
    public bool Has(string tool) => _tools.Any(t => string.Equals(t.Name, tool, StringComparison.Ordinal));

    /// <summary>Calls a management tool and reads its JSON answer as <typeparamref name="T"/>.</summary>
    public async Task<T> CallAsync<T>(string tool, object? arguments = null, CancellationToken cancellationToken = default)
    {
        var text = await CallTextAsync(tool, arguments, cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json)
                   ?? throw new HubToolException("hub.unreadable", $"{tool} answered with nothing.", null);
        }
        catch (JsonException ex)
        {
            throw new HubToolException("hub.unreadable",
                $"{tool} answered in a shape this console does not understand: {ex.Message}",
                "The hub and this console may be different versions; run the same release of both.");
        }
    }

    /// <summary>Calls a tool and returns its text, throwing <see cref="HubToolException"/> for an error result.</summary>
    public async Task<string> CallTextAsync(string tool, object? arguments = null, CancellationToken cancellationToken = default)
    {
        CallToolResult result;
        try
        {
            result = await _client.CallToolAsync(new CallToolRequestParams
            {
                Name = tool,
                Arguments = ToArguments(arguments),
            }, cancellationToken);
        }
        catch (McpException ex)
        {
            throw new HubToolException("hub.failed", ex.Message, null);
        }

        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        if (result.IsError is true)
            throw ReadError(tool, text, Has(tool));
        return text;
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();

    internal static HubToolException ReadError(string tool, string text, bool offered)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("reason", out var reason) && reason.ValueKind == JsonValueKind.String)
            {
                return new HubToolException(
                    root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString()! : "hub.failed",
                    reason.GetString()!,
                    root.TryGetProperty("remedy", out var remedy) && remedy.ValueKind == JsonValueKind.String ? remedy.GetString() : null);
            }
        }
        catch (JsonException)
        {
            // Plain text: the usual shape for anything that is not users__ or permissions__.
        }

        // The proxy answers a tool this user may not use exactly as it answers one that does not
        // exist, so as not to reveal it — which reads as a fault unless it is said plainly.
        return offered
            ? new HubToolException("hub.failed", text, null)
            : new HubToolException("hub.not_offered", text.Length > 0 ? text : $"The hub does not offer {tool} to you.",
                $"Grant {tool} to the user you signed in as, and check the feature is switched on. " +
                $"{HubTools.PermissionsExplain} says why a tool is withheld.");
    }

    private static Dictionary<string, JsonElement>? ToArguments(object? arguments)
    {
        if (arguments is null)
            return null;

        var element = JsonSerializer.SerializeToElement(arguments, Json);
        return element.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    private static HubConnectionException Describe(Exception ex, Uri endpoint, bool keyGiven)
    {
        for (var inner = ex; inner is not null; inner = inner.InnerException)
        {
            if (inner is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
            {
                return new HubConnectionException(keyGiven
                    ? "The hub did not accept that key. It may have been rotated, or its user suspended or deleted."
                    : "This hub needs a key. Sign in with the key of a hub user.", keyRejected: true, ex);
            }
        }

        return new HubConnectionException($"Could not reach the hub at {endpoint}: {ex.Message}", keyRejected: false, ex);
    }
}
