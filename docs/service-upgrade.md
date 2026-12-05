# Service runtime upgrades

Recorded: 2026-12-05. Owner: maintainer. Review before changing runtime or deployment images.

The headless server and desktop projects target .NET 11. The server follows the shared
service, health and deployment contract. The desktop retains its Avalonia UI; it does
not consume the Blazor shell or acquire browser assets through this upgrade.

The proxy and model-router listeners expose GET `/health/live` and `/health/ready`.
Only those two GET routes bypass listener authentication. MCP and model requests retain
their existing authentication and authorization. Health checks report listener lifecycle,
not the availability of every upstream service or model provider. `--healthcheck` checks
each configured listener before starting any service. `--build-info` prints version,
source/build identifiers and the actual runtime for an operator with process access.

Use the normal Dockerfile for a fresh standalone hub. An existing image can also contain
integration executables, browser dependencies, certificates and a process supervisor.
For that deployment, use `deploy/Dockerfile.preserve-runtime` with its immutable image.
The profile replaces only `/app`, adds .NET 11, and preserves the previous runtimes,
integration files, supervisor, entrypoint and mounted state. Existing framework-dependent
integration processes can continue to use their .NET 10 runtime. They are not upgraded
by this profile. The retained operating-system base is a deployment compatibility choice.

Back up config, data, identity, permissions, secrets and routes before replacement.
Keep an independent management route and a rollback image. Compare existing key hashes,
grant behavior, integration tool contracts and restart persistence on a clone first.
Acceptance credentials belong only in that clone; do not reset production credentials.
