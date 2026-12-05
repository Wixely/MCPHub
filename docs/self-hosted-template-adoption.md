# Self-hosted template adoption

Recorded: 2026-12-05. Review: 2026-12-12. Owner: application maintainer.

This application adopts self-hosted-blazor specification 0.3. The template is copied or forked and its reusable source is vendored into the application; builds require no private runtime library feed. The implementation uses .NET 11 with SDK 11.0.100. The template's configured-listener health fix is revision f89fa1086634071debd7d04a4a6fe6f3a9c58c1e.

The headless profile adopts the service contract without the browser shell.

## Compatibility and evidence

The candidate starts from 14b80c9, with the reconciled application/deployment changes and the template adoption. Existing accounts, application data, encryption identity and enabled remote interfaces remain application-owned. Production replacement uses the existing deployment contract with an immutable image and retained rollback material. The deployment evidence below identifies the tested source inputs; release commits can also contain documentation, version and workflow updates.

665 Windows and Linux tests; anonymous and six existing user/grant contracts compared with clone-only synthetic credentials; exact tool schemas and restart behavior; production configuration/key/permission bytes and four integration processes retained; native listener health and runtime/source identity.

The retained runtime build archive has source-manifest SHA-256 bc346576f84bca66f00e46de925c9155b2d48977125d51d1ceae13b4471ea87d. Later source-control metadata and this record do not retroactively change that archive identity. The three pending service-adapter replacements will receive separate source and image identities after Linux acceptance.

## Exceptions and remaining work

This is the headless service profile. Avalonia desktop UI is retained and does not consume the Blazor shell. Existing MCP/model authentication, routes, transports, credentials, permissions and tool contracts are preserved. Only exact GET health routes bypass listener authentication. The runtime-preservation image retains the existing OS, .NET 10 integration runtime, browser dependencies, supervisor and entrypoint. Cassandra and inference engines remain deferred; no inference acceptance is claimed.

For browser consumers, Light/Dark/System, local icon/manifest assets and relevant connection states were exercised during adoption. First-paint capture, complete keyboard traversal and real retry/resume acceptance remain open. No macOS or installed native service-manager support is claimed by this record.

Recommended next action: application maintainer to review the source handoff and deployment evidence. Application maintainer owns broader platform/accessibility acceptance and future template merges. Keep rollback backups and images until the deployment review is accepted.
