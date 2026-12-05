using MCPHub.Web.Components;
using MCPHub.Web.Hub;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

// MCPHub Console: a web page for administering a headless (Docker) MCPHub. It holds no key of its
// own and no back door into the hub — an operator signs in with a hub user's key, and every page is a
// call to the hub's management tools over its MCP endpoint, the way Banter administers a hub. What a
// page can do is therefore exactly what the hub grants that user.
try
{
    var hub = HubConsoleOptions.FromEnvironment();

    var builder = WebApplication.CreateBuilder(args);
    builder.Services.AddSingleton(hub);
    builder.Services.AddScoped<HubSession>();

    builder.Services.AddRazorComponents().AddInteractiveServerComponents();
    builder.Services.AddCascadingAuthenticationState();
    builder.Services.AddAuthorization();
    builder.Services
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/login";
            options.Cookie.Name = "mcphub-console";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = true;
        });

    // The cookie carries the operator's hub key, encrypted with these keys. Kept on a volume, a restart
    // does not sign everyone out; without one they are regenerated and it does.
    var dataProtection = builder.Services.AddDataProtection().SetApplicationName("MCPHub.Web");
    if (Environment.GetEnvironmentVariable("MCPHUB_WEB_KEYS_DIR") is { Length: > 0 } keys)
        dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keys));

    var app = builder.Build();

    if (!app.Environment.IsDevelopment())
        app.UseExceptionHandler("/error", createScopeForErrors: true);

    app.UseAuthentication();
    app.UseAuthorization();
    app.UseAntiforgery();

    app.MapStaticAssets();
    app.MapGet("/healthz", () => Results.Text("ok"));
    app.MapPost("/logout", async (HttpContext context, [FromForm] string? returnUrl) =>
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.LocalRedirect("/login");
    });

    app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

    Console.WriteLine($"MCPHub Console administering {hub.Endpoint}");
    await app.RunAsync();
    return 0;
}
catch (Exception ex) when (ex is ArgumentException)
{
    Console.Error.WriteLine("MCPHub Console could not start: " + ex.Message);
    return 1;
}
