using MCPHub.Web.Hub;
using Microsoft.AspNetCore.Components;

namespace MCPHub.Web.Components;

/// <summary>
/// What every console page shares: the operator's hub session, and one place a failed call lands so
/// the page can show the hub's reason and remedy instead of a stack trace.
/// </summary>
public abstract class HubPage : ComponentBase
{
    [Inject]
    protected HubSession Session { get; set; } = default!;

    /// <summary>The last failure, shown by the page; cleared when the next call starts.</summary>
    protected Exception? Error { get; set; }

    /// <summary>True while a call is in flight, to disable buttons.</summary>
    protected bool Busy { get; private set; }

    /// <summary>The connected client, or <see langword="null"/> before the first successful connect.</summary>
    protected HubClient? Client { get; private set; }

    /// <summary>Whether the hub offers <paramref name="tool"/> to this user.</summary>
    protected bool Offers(string tool) => Client?.Has(tool) ?? false;

    protected override Task OnInitializedAsync() => RunAsync(LoadAsync);

    /// <summary>Loads the page's data. Called on first render and by <see cref="ReloadAsync"/>.</summary>
    protected abstract Task LoadAsync(HubClient client);

    /// <summary>Re-lists tools (grants may have changed) and loads again.</summary>
    protected Task ReloadAsync() => RunAsync(async client =>
    {
        await client.RefreshToolsAsync();
        await LoadAsync(client);
    });

    /// <summary>Runs one hub operation, catching what the hub reports so the page can show it.</summary>
    protected async Task RunAsync(Func<HubClient, Task> operation)
    {
        Busy = true;
        Error = null;
        try
        {
            Client = await Session.GetAsync();
            await operation(Client);
        }
        catch (HubConnectionException ex)
        {
            Error = ex;
            await Session.ResetAsync();
        }
        catch (HubToolException ex)
        {
            Error = ex;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            // The session itself broke (the hub restarted, say): the next call reconnects.
            Error = new HubConnectionException("Lost the connection to the hub: " + ex.Message, keyRejected: false, ex);
            await Session.ResetAsync();
            Client = null;
        }
        finally
        {
            Busy = false;
        }
    }
}
