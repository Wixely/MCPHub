<p align="center">
  <img src="src/MCPHub.App/Assets/mcphub.png" alt="MCPHub logo" width="96" height="96">
</p>

<h1 align="center">MCPHub</h1>

**One app to install, run and update the MCPSharp servers — and one URL to point your AI client at.**

MCPSharp is a suite of MCP (Model Context Protocol) servers that let an AI assistant do real work: query your databases, drive a browser, manage GitHub and GitLab, administer remote machines, control Docker, read your mail. Each one is a separate program with its own version, config file and port.

Running a handful of them by hand gets old quickly. MCPHub does it for you.

![The Services page, listing every managed MCP server with its port, version and run state](docs/screenshots/01-services.png)

## Why you'd want it

- **Install with one click.** MCPHub fetches the right release from GitHub and unpacks it. No zips, no PATH, no guessing which build you need.
- **Keeps everything up to date.** It checks each server's latest release and shows you a coloured dot when one is behind.
- **Starts servers for you.** Tick *Auto* and a server comes up whenever MCPHub launches, quietly in the background.
- **One endpoint instead of fifteen.** The built-in proxy aggregates every running server behind a single URL, so your AI client needs one line of config no matter how many servers you run.
- **No runtime to install.** The self-contained builds bundle everything they need.

## Install

Download the latest release for your platform from the [Releases page](https://github.com/Wixely/MCPHub/releases), unzip it anywhere, and run `MCPHub`.

There's no installer and nothing is written outside your own user folders.

## First run

1. **Open MCPHub.** You land on the **Services** page, listing every server it knows about.
2. **Install what you want.** Click **Install** on a row. A progress bar replaces the buttons; when it finishes the version appears under *Installed*.
3. **Start it.** Click **Start**. The state dot goes amber (*Starting*) then green (*Running*).
4. **Tick *Auto*** on anything you want up automatically next time.
5. **Go to the Proxy page** and copy the client snippet into your AI client's config.

That's it. You don't need to know any server's port — the proxy handles routing.

## One endpoint for your AI client

The **Proxy** page is the important one. It runs a single MCP endpoint that forwards to every server you have running, namespacing each one's tools so nothing collides.

![The Proxy page, showing the single aggregated endpoint and the servers behind it](docs/screenshots/04-proxy.png)

Click **Copy snippet** and paste it into your client:

```json
{
  "mcpServers": {
    "mcphub": {
      "url": "http://127.0.0.1:5800/mcp"
    }
  }
}
```

Add or remove servers later and your client config never changes — the proxy picks them up as they start and stop.

The tool list of each server is read when it connects. If a server changes its tools while it is running — most likely one you added yourself, which MCPHub does not restart — press **Refresh** on its row under *Connected servers*, or **Refresh all**, and the proxy reconnects and re-lists it. Refreshing a single server then shows what changed: tools added, removed or renamed, and for the rest any parameter added or removed, a type or required-ness changed, different allowed values or defaults, and changed result schemas or hints.

### Adding your own servers

The Proxy page also aggregates MCP servers MCPHub doesn't manage — any HTTP endpoint, or a local command spoken to over stdio. Give it a name, the URL or command, and it joins the same aggregated endpoint under its own tool namespace.

If the server needs a credential, put it in the **Token** box:

| Transport | Leave the left box empty | Fill in the left box |
| --- | --- | --- |
| HTTP | `Authorization: Bearer <token>` | that header name, token sent verbatim (e.g. `X-API-Key`) |
| stdio | `MCP_AUTH_TOKEN=<token>` in the child process | that variable name instead |

Tokens are held in MCPHub's encrypted secret store — DPAPI on Windows, a user-only file elsewhere — and never written to `settings.json`, which records only *how* the token is sent. Use **Replace token** on a server's row when a credential rotates, and **Clear token** to drop it; removing a server deletes its token too. Nothing is ever passed on a stdio command line, where any process listing would show it.

## The pages

### Services

Everything MCPHub manages, one row each. The **search box** above the list narrows it as you type — by display name or product name, so both `mail` and `mailcal` find Mail & Calendar.

![Searching the services list narrows it to matching servers and shows a match count](docs/screenshots/08-services-search.png)

| Column | Meaning |
| --- | --- |
| **Port** | The port this server listens on, read from its own config file. `auto` until it's installed, because that's when the config arrives. |
| **Installed** | The version you have, or `—` if it isn't installed. |
| **Latest** | The newest release on GitHub. The dot is green when you're current, amber when an update is waiting. |
| **State** | Grey *Stopped*, amber *Starting*, green *Running*, red if it faulted. |
| **Auto** | Start this server automatically when MCPHub launches. |

The buttons:

| Button | Does |
| --- | --- |
| **Install** / **Update** / **Reinstall** | Label follows what's needed. Your config is preserved. |
| **Start** / **Restart** | Starts a stopped server. Once it's running the same button reads **Restart** and stops then starts it — which is what you want after editing a config. |
| **Stop** | Stops it without starting again. |
| **Config** | Opens that server's JSON in your editor. Servers that read more than one config file (Remote Admin) get a dropdown listing all of them. |
| **Logs** | Jumps to the Logs page filtered to this server. |

**Check for updates** refreshes the *Latest* column for everything at once. MCPHub remembers the answer, so it doesn't hit GitHub every time you open it.

![The Config button opens a menu when a server reads more than one config file](docs/screenshots/09-config-dropdown.png)

> **First time opening an extra config file?** Some servers ship their secondary files as `.example.json` templates so an update can never overwrite your real data. Picking one from the Config dropdown renames the template into place and opens it, pre-filled with the right shape.

### Router

The **Router** page gives users a stable local OpenAI-compatible model endpoint, separate from the MCP tool proxy. Add model outputs with their API base URLs, optional upstream bearer keys, and optional model overrides. Then give a user from the **Users** page access: it uses the key it already holds, so one key reaches the models here and the tools on Permissions.

Access is separate from existing: a user made for tools alone cannot reach models until it is given access here, and removing access leaves its key and its tools untouched. Suspending it on the Users page stops everything at once.

The Router is the one exception to **Enable all users**: it has no no-key mode, so only the users listed here can reach the endpoint whichever way the hub is set. A banner says so while everyone is allowed elsewhere, since a flat `401` with nothing on screen explaining it is the alternative.

Choose a **global default** output, or give a user its own. Changes apply to the next request without reconfiguring anything at the far end; requests already streaming finish where they started.

**Test** an output before a user depends on it — it asks the provider for its model list, generates no tokens, and reports a bad URL, a rejected key or a model name the provider does not offer. Each row shows when that user last reached the Router, how many requests it has made, and whether it is suspended.

The Router is off by default and listens on `http://127.0.0.1:5801/v1`. Set **Bind address** to `0.0.0.0` to accept connections from your network, or to one interface's address to bind that network alone; **Apply listener** rebinds a running Router immediately, without restarting MCPHub.

See [Model Router setup and supported APIs](docs/model-router.md) for streaming support, credential storage, and compatibility limits.

### Diagnostics

Every connected server and the tool calls it exposes through the proxy. This is where you confirm your client really can see what you think it can — expand a server to list its calls, or filter by name across all of them.

![The Diagnostics page, listing connected servers and their aggregated tool calls](docs/screenshots/06-diagnostics.png)

### Logs

Output from any server, or from the proxy itself. Pick a source, filter the lines, and **Copy** or **Save** when you need to send someone the evidence.

![The Logs page showing proxy output](docs/screenshots/05-logs.png)

This is the first place to look when a server won't start.

### Recipes

A small knowledge base of *"if X then Y"* notes on how to combine servers to finish a task no single server can. The canonical example: Kodi's tools are useless until Kodi is running — but on Android, ADB can launch it, and on a Windows or Linux box, Remote Admin can start it. Once an agent works that out, it can save the combination as a recipe ("Access Kodi") and never rediscover it.

Recipes are server-agnostic — a recipe just names the server keys involved (`kodi`, `adb`, `remoteadmin`, or any user-added server). Agents read and write them through the proxy:

| Tool | Does |
| --- | --- |
| `recipes__list` | All recipes, optionally filtered by `query` text or `service` key |
| `recipes__get` | One recipe by id |
| `recipes__add` | Save a new recipe: `title`, `when`, `then`, `services`, optional `notes` |
| `recipes__update` | Change some fields of an existing recipe |
| `recipes__remove` | Delete one |

The proxy also tells connecting clients (via the MCP `instructions` field) that recipes exist and when to consult them, so an agent checks before a multi-server task rather than after it fails.

The page lets you curate the same store by hand: search, add, edit and delete, with a live view of what agents have saved. Recipes are deliberately short — the fields are size-limited — and live in `recipes.json` beside your settings, so they can be backed up or edited directly.

Two checkboxes at the top of the page decide what agents may do. They take effect immediately; disabled tools simply disappear from the proxy's tool list.

| Checkbox | Off means | Headless / Docker flag |
| --- | --- | --- |
| **Let agents use recipes** | No `recipes__*` tools are exposed at all. The page still works for you. | `MCPHUB_RECIPES_ENABLED=false` |
| **Let agents add and edit recipes** | Agents get `recipes__list` and `recipes__get` only — they can consult recipes but not change them. | `MCPHUB_RECIPES_AGENT_EDIT=false` |

The environment variables win over the checkboxes when set (`true`/`false`, `1`/`0`, `yes`/`no`, `on`/`off`), so a container can pin the policy with `-e MCPHUB_RECIPES_AGENT_EDIT=false`; the page then shows the checkbox locked and says which variable is pinning it.

### Users

Who may use this hub. A user is made once here and holds one key; **Router** then decides which models it may reach and **Permissions** which tools. Those two pages only ever name users made here, which is why they sit together in the sidebar.

Who gets in is one choice, made with two buttons at the top of the page. **Enable all users** is the default and how MCPHub has always worked on your own machine: it binds loopback and anything reaching it gets every tool, no key needed. **Enable per-user permissions** means every program must authenticate with a user's key, and each gets only what it has been given.

Switching asks first, because there is no halfway state: with per-user permissions on, no-key access is not available, so anything not set up as a user — with that user's key in its own MCP configuration — stops working immediately. Switching back is confirmed too, since it hands every tool to anything that can reach the hub.

Adding a user issues its key, **shown once** — only the hash is stored, so a lost key is rotated rather than looked up. The list shows the first eight characters of the hash, enough to tell two keys apart and no use for getting in.

Unchecking **Enabled** suspends a user: its key stops working everywhere at once, and its models and tools are kept for when it is enabled again. Removing takes the user, its key, its models and its tools together.

A `router.json` written before this page existed is migrated on first load, so every key the old Router issued keeps working — and now works on the proxy too.

| Switch | Does | Headless / Docker flag |
| --- | --- | --- |
| **Enable all users** / **Enable per-user permissions** | Everything gets every tool with no key, or every program authenticates as a user and gets only what it has been given. | Set in the permissions document |
| **Let users manage this hub** | Exposes `users__*` and `permissions__*`, so another application can add users and grant tools. **Off by default** — a user holding them can grant itself anything. | `MCPHUB_ADMINISTRATION_ENABLED=true` |

A warning appears when users exist while a key is not required: nothing they have been given applies, because everything is being let in regardless. Reasonable while setting a hub up, never somewhere to stay.

### Permissions

Which tools each user may use. Users themselves are on the **Users** page, and a user starts with no tools at all — issuing a key is not the same as handing over the hub.

While **Enable all users** is on, a banner says so: every program already gets every tool, so nothing set here applies until per-user permissions are on.

Pick tools with checkboxes. **Services** lists one box per MCP service and the hub's own groups — ticking one grants that service whole, including tools it adds later. **Every tool** lists them all with a filter, so a run of rows can be selected and ticked with Space, and **Select all** / **Select none** work on whatever the filter is showing. Ticking every tool of a service is the same as ticking the service, so switching between the two lists never changes what a user is allowed.

**Everything** is a checkbox of its own, because it covers services that are not installed yet — which is what makes installing possible — and the tools that manage this hub. Give it only to a user you trust to run the place.

A grant naming something the hub cannot currently see — a tool of a service that is not connected, or one not installed yet — is listed under **Also granted** and kept exactly as written; the box beneath adds one by hand. A picker that can only show what exists must not delete what it cannot show.

Every user is listed whether or not it has been given anything, since a user with a key and nothing else is exactly the case worth seeing. A suspended user is flagged here too — what it has been given applies to nothing until it is enabled.

**Why can this user not use a tool?** The box at the bottom answers it. Several things can withhold one tool at once — what the user has been given, whether it is suspended, a feature switch, an environment variable pinning one of those — so fixing one changes nothing and looks like the fix failed. Name a user and a tool and every reason is listed, each with what to change.

### Agent

[DaggerAgent](https://github.com/Wixely/DaggerAgent) is an LLM agent that drives the whole suite through the proxy. Install it here and MCPHub wires it to the proxy for you. Run it as an interactive CLI, a web UI, or a background job poller.

DaggerAgent publishes a build for each .NET version, and MCPHub installs the **.NET 11** one (releases from before v1.17.0 have a single build, which MCPHub still installs). With **Download self-contained builds** turned off, that means the .NET 11 runtime must be installed.

![The Agent page](docs/screenshots/03-agent.png)

### Engine

[Slopworks](https://github.com/Wixely/Slopworks) runs a local vLLM server with an OpenAI-compatible API, so the agent can use a model on your own machine instead of a hosted one. MCPHub shows whether the container and API are healthy and can add the endpoint to DaggerAgent for you.

![The Engine page showing vLLM server status](docs/screenshots/02-engine.png)

### Settings

![The Settings page](docs/screenshots/07-settings.png)

| Setting | What it does |
| --- | --- |
| **Shared servers folder** | Where servers are installed. Change it to put them on another drive. |
| **Download self-contained builds** | On by default. Bundles the .NET runtime — bigger downloads, but nothing to install. Turn it off only if you already have the .NET runtime. |
| **Proxy port / bind** | The aggregated endpoint. `127.0.0.1` keeps it on this machine; change the bind address to reach it from your network. Saving moves a running proxy straight onto the new address — no restart. |
| **Agent management** | Off by default. Lets agents on the proxy list, start/stop/restart, install/update and check updates for the managed servers through `mcphub__*` tools — see [Letting agents manage servers](#letting-agents-manage-servers). Applies immediately, no Save needed. |
| **Run MCPHub when I sign in** | Starts MCPHub with your Windows or Linux session. Registered against your user account only — no administrator rights, no effect on other accounts — and applied immediately. It lives in the OS rather than in `settings.json`, so turning it off in Task Manager's Startup tab is reflected here, and an exported settings archive never carries it to another machine. |
| **System tray** | Whether minimising and closing hide to the tray instead of exiting. The tray icon's right-click menu also offers **Restart MCPHub**, which stops every managed server cleanly and starts the app again. |
| **GitHub token** | Optional. Lifts GitHub's 60-requests-per-hour limit on update checks. Stored encrypted (DPAPI on Windows). |
| **Configuration files** | Opens `settings.json` in your editor, or the folder holding it alongside `secrets.json`, `router.json` and `recipes.json`. MCPHub reads `settings.json` at startup, so edit it with the app closed. |
| **Back up and move settings** | Exports the categories you tick — general and proxy, user-added MCP servers, Router routes, recipes, agent and engine, appearance, tokens and keys — to a zip, and imports the same selectively. Give a password and every entry is encrypted (AES-256-GCM from a PBKDF2-SHA256 key); tokens and keys can only be exported with one, since they are re-wrapped for whichever machine imports them. |

## The servers it manages

| Server | Port | What it's for |
| --- | --- | --- |
| [Azure DevOps](https://github.com/Wixely/AzureDevopsMCPSharp) | 5700 | Boards, repos, pipelines and wikis |
| [GitHub](https://github.com/Wixely/GithubMCPSharp) | 5701 | Repositories, issues, pull requests, Actions |
| [GitLab](https://github.com/Wixely/GitlabMCPSharp) | 5702 | Projects, merge requests, pipelines |
| [Home Assistant](https://github.com/Wixely/HomeAssistantMCPSharp) | 5703 | Smart-home entities and automations |
| [Playwright](https://github.com/Wixely/PlaywrightMCPSharp) | 5704 | Cross-browser automation |
| [Proxmox](https://github.com/Wixely/ProxmoxMCPSharp) | 5705 | Virtual machines and containers |
| [Remote Admin](https://github.com/Wixely/RemoteAdminMCPSharp) | 5706 | Windows (WinRM) and Linux (SSH) administration |
| [RouterOS](https://github.com/Wixely/RouterOSMCPSharp) | 5707 | MikroTik router management |
| [Paperless-ngx](https://github.com/Wixely/PaperlessNgxMCPSharp) | 5708 | Search and manage a document archive |
| [Chrome DevTools](https://github.com/Wixely/ChromeDevToolsMCPSharp) | 5709 | Drive Chrome via the DevTools Protocol |
| [Noteworthy](https://github.com/Wixely/NoteworthyMCPSharp) | 5711 | Create and edit MIDI music files |
| [SQL](https://github.com/Wixely/SQLMCPSharp) | 5712 | MSSQL, MySQL, Oracle and SQLite |
| [Kodi](https://github.com/Wixely/KodiMCPSharp) | 5720 | Browse and control Kodi media centres |
| [Redis](https://github.com/Wixely/RedisMCPSharp) | 5713 | Read, write, search and diagnose Redis |
| [Repo Detox](https://github.com/Wixely/RepoDetox) | 5714 | Clean secrets and history out of git repos |
| [ComfyUI](https://github.com/Wixely/ComfyUIMCPSharp) | 5715 | Image generation with live progress |
| [Portainer](https://github.com/Wixely/PortainerMCPSharp) | 5716 | Docker stacks and containers via Portainer |
| [Mail & Calendar](https://github.com/Wixely/MailCalMCPSharp) | 5717 | Outlook, Gmail and IMAP mail plus calendars |
| [Bambu Lab](https://github.com/Wixely/BambuMCPSharp) | 5718 | Bambu Lab X1-series printers in LAN mode |
| [ADB](https://github.com/Wixely/ADBMCPSharp) | 5719 | Guarded Android Debug Bridge device access |
| [WordPress](https://github.com/Wixely/WordpressMCPSharp) | 5721 | Build, manage and diagnose WordPress sites (incl. WooCommerce) |

These are each server's shipped default. MCPHub doesn't assume them — it reads the port from the
server's own config after install, so changing one there is all it takes and the Services list
follows.

Most servers need configuring before they're useful — a connection string, an API token, the address of the thing they talk to. Click **Config** on the row to open that server's JSON, then **Stop** and **Start** it to pick up the change. Each server's own README documents its settings.

> **A note on safety.** Servers that can change things ship **read-only by default**. Deleting a stack, dropping a table or restarting a machine stays blocked until you explicitly turn it on in that server's config. This is deliberate — check the server's README before you loosen it.

## Letting agents manage servers

An agent talking to the proxy can also be allowed to manage the servers behind it — bring up the one whose tools it needs, apply an update, or tell you a newer MCPHub is out. **This is off by default**: turn it on under **Settings → Agent management**, where one master switch and three capability switches decide what agents get. They take effect immediately; tools an agent may not use simply disappear from the proxy's tool list.

| Switch | Grants | Headless / Docker flag |
| --- | --- | --- |
| **Let agents manage servers** | `mcphub__list_services` — every managed server with its install state, versions, run state and port. Everything below needs this on. | `MCPHUB_AGENT_MANAGEMENT_ENABLED=true` |
| **Start, stop and restart servers** | `mcphub__start`, `mcphub__stop`, `mcphub__restart` | `MCPHUB_AGENT_MANAGEMENT_CONTROL=false` |
| **Install and update servers** | `mcphub__install`, `mcphub__update` | `MCPHUB_AGENT_MANAGEMENT_INSTALL=false` |
| **Check GitHub for server and MCPHub updates** | `mcphub__check_service_updates`, `mcphub__check_hub_update` | `MCPHUB_AGENT_MANAGEMENT_UPDATE_CHECKS=false` |

As with recipes, an environment variable wins over the checkbox when set (`true`/`false`, `1`/`0`, `yes`/`no`, `on`/`off`), and the page shows the checkbox locked with the variable that is pinning it.

| Tool | Does |
| --- | --- |
| `mcphub__list_services` | Lists every server. Optional `query` narrows by name or key. |
| `mcphub__start` | Starts an installed server and waits (`wait_seconds`, default 30) for it to report healthy. Its tools then appear in the proxy. |
| `mcphub__stop` | Stops a running server. |
| `mcphub__restart` | Stop then start — the usual move after you have edited a server's config. |
| `mcphub__install` | Installs a server that is not installed, from its latest GitHub release. `start: true` brings it up afterwards. Refuses if already installed. |
| `mcphub__update` | Checks for a newer release and installs it, preserving your config and restarting the server if it was running. Does nothing when up to date unless `force: true`. |
| `mcphub__check_service_updates` | Checks GitHub for one server or all of them. Installs nothing. |
| `mcphub__check_hub_update` | Compares the running MCPHub with its newest release. MCPHub never replaces itself — the agent is told to give you the release page URL. |

Every server is addressed by its key (`kodi`, the prefix on its tool names), its product name (`KodiMCPSharp`) or its display name. Operations on the same server are serialised, so an agent cannot start what it is halfway through updating. Anything an agent does is written to that server's log, so the Logs page shows who drove a change.

What agents **cannot** do through these tools, by design: read or edit a server's config files, or read logs. If a server won't start, the agent is told to ask you — the Logs page is yours.

The proxy's MCP `instructions` describe the granted capabilities to a connecting client, so an agent knows it can start a stopped server rather than reporting its tools as missing.

## Updating

**Check for updates** on the Services page refreshes every row. Where an update is waiting the button becomes **Update**; click it and MCPHub stops the server, replaces the binaries, keeps your config, and starts it again if it was running.

Before an update touches anything, every config file that server uses is copied into a folder of its own: `config-backups/<Server>/<date>-<time>_<old>-to-<new>/` in MCPHub's data folder (`%LocalAppData%\MCPHub` on Windows, `~/.local/share/MCPHub` on Linux, `/data` in a container). That includes the main config, its `.Local` and environment overrides, and secondary files such as Remote Admin's inventories, wherever its config points them. Files from the servers folder keep their path under `install/`; files from elsewhere go under `external/<n>/`; `manifest.json` lists where each one came from. If any of them can't be copied, the update stops before anything is overwritten.

MCPHub updates itself the same way from the **Updates** page.

## Running it headless

MCPHub also runs without a window: the same hub, hosted by a container's lifetime instead of a
desktop's. It serves the same `/mcp` endpoint with the same tools, the same users and the same
permissions — one hub with two heads, rather than a second, thinner one that would drift.

It carries both listeners, switched independently: the **MCP proxy** on 5800 and the **Model Router**
on 5801. Run one, the other, or both. They are one image because they are one hub — the same users
document answers for both, so a key reaches a tool and a model, and suspending that user stops both.
Two containers would mean two copies of that document and nothing keeping them in agreement.

```powershell
docker compose -f src/MCPHub.Server/compose.yaml up --build
```

Or built and run by hand:

```powershell
docker build -f src/MCPHub.Server/Dockerfile -t mcphub:local .
docker run --rm -p 127.0.0.1:5800:5800 `
  -v mcphub-config:/config -v mcphub-data:/data `
  -e MCPHUB_ADMINISTRATION_ENABLED=true mcphub:local
```

Point an MCP client at `http://127.0.0.1:5800/mcp`, exactly as for the desktop.

| Environment variable | Meaning |
| --- | --- |
| `MCPHUB_CONFIG_DIR` | Where settings, users, permissions and routes live. `/config` in the image. |
| `MCPHUB_DATA_DIR` | Where downloaded servers and their working files live. `/data` in the image. |
| `MCPHUB_PROXY_ENABLED` | Whether to serve the MCP proxy. **On** unless switched off. |
| `MCPHUB_PROXY_BIND` | What the proxy binds. `0.0.0.0` here — loopback would be reachable only from inside the container. |
| `MCPHUB_PROXY_PORT` | The proxy's port inside the container. 5800 by default. |
| `MCPHUB_ROUTER_ENABLED` | Whether to serve the Model Router. **Off** unless asked for: it forwards to upstream providers, and a listener with no outputs configured answers every request with a 503. |
| `MCPHUB_ROUTER_BIND` | What the Router binds. The same variable name the standalone Router host used. |
| `MCPHUB_ROUTER_PORT` | The Router's port inside the container. 5801 by default. |
| `MCPHUB_ADMINISTRATION_ENABLED` | Exposes `users__*` and `permissions__*`, so another application can add users and grant tools over the same endpoint. **Off unless set** — the same variable, with the same meaning, as the desktop's switch. |
| `MCPHUB_ADMIN_KEY` | An admin key you define. A caller presenting it as `Authorization: Bearer <key>` gets every tool, whatever the grants say, and the `users__*` / `permissions__*` / `hub__*` tools even with administration off. At least 24 characters, except when `DOTNET_ENVIRONMENT=Development`, where a shorter key is accepted with a warning. Unset by default. |
| `MCPHUB_ADMIN_KEY_FILE` | The same, read from a file. Use this with a Docker secret. Set one of the two, not both. |

A port that is not a port stops the process rather than binding a different one, and so does asking
for both listeners on one address and port — Kestrel's own answer to that is a bind error naming
neither of them. Switching both off is refused too: a container that starts, logs nothing wrong and
answers nothing is indistinguishable from a broken one.

Both directories are written to. Identity, permissions and routes are edited through the management
tools, which is the reason to run this headless at all, so mount them — a hub that forgets every key
it issued when the container is replaced is worse than one that will not start. A deployment that
wants its policy fixed should mount the read-only `users.json` and `permissions.json` the deployment
sources read instead.

The listener is the deployment's: a port chosen on somebody's desktop and carried in on a mounted
config would leave the published port pointing at nothing, so the environment wins and the proxy
starts whatever `StartProxyOnLaunch` says. A container is running because somebody started it.

**The admin key.** Set `MCPHUB_ADMIN_KEY_FILE` (or `MCPHUB_ADMIN_KEY`) and that key reaches the proxy as administrator. Use it to set up a fresh hub before any user exists, or to get back in if every user key is lost. It is not a user, so it never appears on the Users page, and nothing done to users can lock it out. Change it by changing the deployment. It does not switch on features the deployment left off: `MCPHUB_AGENT_MANAGEMENT_*` and `MCPHUB_RECIPES_*` still decide whether those tools exist at all. The hub refuses to start if both variables are set, if the file can't be read, or if the key is shorter than 24 characters.

**Setting one up from another application.** With administration on, everything below is MCP tool
calls against `/mcp` — no second API, no second authentication story:

1. `users__create` — issues a key, returned once.
2. `permissions__set_grants` — says what that user may use (`kodi__*`, `recipes__list`, `*`).
3. `permissions__set_allow_unauthenticated` with `allowed: false` — from then on a caller with no
   key is refused and each key sees only what it was granted. Anything not set up as a user stops
   working at that moment, so do it last.
4. `permissions__explain` when something is missing: it lists *every* reason a tool is withheld.

The service-management tools (`mcphub__install`, `start`, `stop`, …) stay behind their own switch and
are off here as they are on the desktop: installing binaries into a container means a writable `/data`
and an image that can run what it downloads, which is a deployment's decision rather than a default.
`MCPHUB_AGENT_MANAGEMENT_ENABLED=true` turns them on.

The [headless Router sample](samples/HeadlessRouter/README.md) still exists for one case this image
does not cover: configuration mounted **read-only**, with keys read from secret files or the
environment and nothing written back. This image writes — that is what makes it administrable.

### The web console

`src/MCPHub.Web` runs a headless hub from a browser, with the desktop's pages: **Services** (install, start, stop, update, auto-start, and editing every config file a server reads), **Logs**, **Proxy** (connected servers, refreshing them, servers you add yourself and their tokens), **Diagnostics**, **Recipes**, **Users**, **Router**, **Permissions** and **Settings**, including backup and restore. The compose file runs it beside the hub on `http://127.0.0.1:5880`.

It has no back door into the hub and holds no key of its own. It is an MCP client of `/mcp`, like Banter: you sign in with a key, and every page is a tool call as that key's user. Most pages use the `hub__*` tools, which read config files and logs and restore settings. So they go only to the **admin key** and to users granted `hub__*` (or a single `hub__` tool) by name. A `*` grant does not include them, and neither does letting unauthenticated callers in. They also need administration on, like `users__*` and `permissions__*`.

The quickest setup is the admin key: set `MCPHUB_ADMIN_KEY_FILE` on the hub and sign in to the console with that key. Without one:

1. Start the hub with `MCPHUB_ADMINISTRATION_ENABLED=true`.
2. While the hub still allows unauthenticated callers, sign in to the console with the key field empty, add a user for yourself on **Users**, and copy its key. It is shown once.
3. That empty sign-in can't reach the `hub__` tools, so on **Permissions** grant your user `users__*`, `permissions__*` and `hub__*`. Then **Require a key**, sign out, and sign back in with your key.

**What the container decides.** The proxy's and the Router's address and port, and `MCPHUB_ADMINISTRATION_ENABLED` when it's set, come from the container's environment. The hub writes them over its stored settings at every start. The console shows them as locked, refuses to change them, and puts them back after a restore. The `MCPHUB_AGENT_MANAGEMENT_*` and `MCPHUB_RECIPES_*` variables lock their switches the same way. There is no button to stop the proxy or move it, because the console reaches the hub through it.

**Backups** are the same archive the desktop's Settings page writes, so settings move between the desktop app and a container in both directions. Archives now include a **Permissions** category (grants, whether callers need a key, and the administration switch). An MCPHub older than this release refuses an archive that contains it, so leave Permissions unticked when exporting for an older one.

Saving a config file from the console first copies every config file that server reads into `config-backups/` under the data folder, as an update does.

| Environment variable | Meaning |
| --- | --- |
| `MCPHUB_URL` | The hub's MCP endpoint. `http://mcphub:5800/mcp` in the image. |
| `MCPHUB_WEB_KEYS_DIR` | Where the console keeps the keys that encrypt its sign-in cookie, which carries your hub key. `/keys` in the image; mount it, or every restart signs everyone out. |
| `ASPNETCORE_HTTP_PORTS` | The console's port inside the container. 8080 by default. |

Your hub key travels in that cookie, so publish the console beyond loopback only behind HTTPS.

## Where things live

| | |
| --- | --- |
| Installed servers | The *Shared servers folder* from Settings |
| Your settings | Your user config folder, under `MCPHub` |
| Recipes | `recipes.json`, beside your settings |
| Logs | Beside the installed servers, in `logs` |
| Single-instance lock | `mcphub.lock` in your user data folder |

Each server keeps its config in a `<ServerName>.json` next to its executable, so updating never overwrites your settings.

## Troubleshooting

**A server won't start.** Open **Logs**, pick that server, and read the last few lines. The usual causes are a missing setting in its config or a port already in use.

**MCPHub won't open and no window appears.** Only one MCPHub may run at a time: it binds a fixed proxy port, starts each service on its own fixed port, and writes to a shared servers folder, so a second instance would fight the first for all three. Starting it again therefore does not start a second copy — it brings the running one's window forward, the same as clicking its tray icon, and exits with code `0`. If the window still does not appear, the running instance did not answer: that launch exits with code `2` and explains itself on standard error, which you will see if you started it from a terminal. Look for the tray icon in the notification area, since **Close to tray** keeps MCPHub alive after you close the window.

If you genuinely want another instance — testing a new build against an old one, say — pass `--allow-multiple-instances`. Nothing else is changed by that switch: both instances will still compete for the proxy port and the servers folder, so point the second one at a different port and folder in **Settings** first.

The lock is an exclusive lock the operating system holds on `mcphub.lock` for as long as the process lives. It is released even if MCPHub is killed, so a leftover `mcphub.lock` file never blocks a restart and should not be deleted by hand.

**Two servers fighting over a port.** Each server's port lives in its own JSON under `Server` → `Port`. Change one, then stop and start it.

**Updating MCPHub itself.** The Updates page compares the running build with the newest release, automatically at most once every 48 hours (switch it off in Settings). On a published build, **Install … and restart** downloads the zip for your platform, checks its size and SHA-256 against the release's checksum file, and closes. The downloaded build then waits for the old one to exit, copies itself over the executable (keeping the previous one as `MCPHub.exe.old`, or `MCPHub.old` on Linux) and starts it; the new build removes the `.old` file and the download. A running build is never replaced in place, because a single-file .NET app keeps reading its own file while it runs. If installing or starting the new build fails, the previous build is put back and started with a banner saying why, and the steps are logged to `update.log` in the MCPHub data folder. A build run from `dotnet run` or a bin folder cannot replace itself; use the release page.

**"Couldn't reach GitHub."** Update checks are rate-limited to 60 an hour without a token. Add a GitHub token in **Settings** to lift it — read-only public access is enough.

**My client can't see any tools.** Check the **Proxy** page shows the proxy running and at least one server *Connected*. A server has to be **Running** on the Services page before the proxy will pick it up.

**Nothing is listed as Connected.** Servers connect a moment after they start. If a server sits at *Starting* it's failing its health check — check its logs.

**A server I added was updated and its new tools aren't showing.** Tools are listed once, when the server connects. Press **Refresh** on its row on the Proxy page (or **Refresh all**) to reconnect and re-list it; the same button retries a *Faulted* server at once instead of waiting for its backoff.

**A server I added keeps faulting with 401 or "unauthorized".** Its row on the Proxy page names how it authenticates. *"No token"* means nothing is being sent — use **Set token**. *"BearerToken configured — token missing"* means the mechanism is set but the secret store has no value for it, which also shows as a warning in the logs; set the token again. If the server wants an API-key header rather than a bearer token, name that header in the box to the left of the token.

## Licence

MIT. See [LICENSE](LICENSE).

The .NET 11 service health routes and integration-preserving deployment profile are
documented in [Service runtime upgrades](docs/service-upgrade.md).
