# Built from the repository root:
#   docker build -f src/MCPHub.Server/Dockerfile -t mcphub:local .
FROM mcr.microsoft.com/dotnet/sdk:11.0.100-resolute@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Build.targets Directory.Packages.props NuGet.config ./
COPY src/MCPHub.Core/ src/MCPHub.Core/
COPY src/MCPHub.Processes/ src/MCPHub.Processes/
COPY src/MCPHub.Proxy/ src/MCPHub.Proxy/
COPY src/MCPHub.Hosting/ src/MCPHub.Hosting/
COPY src/MCPHub.Hub/ src/MCPHub.Hub/
COPY src/MCPHub.Server/ src/MCPHub.Server/
RUN dotnet publish src/MCPHub.Server/MCPHub.Server.csproj -c Release -o /out \
    --no-self-contained -p:UseAppHost=false -p:DebugType=none -p:DebugSymbols=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-resolute@sha256:529e320c926237e4e65460db697c580d8f83c0c573bb340e6846a7e8d46cb8bf AS runtime
ARG SOURCE_REVISION=not-recorded
ARG SOURCE_DIGEST=not-recorded
ENV APPLICATION_SOURCE_REVISION=$SOURCE_REVISION APPLICATION_BUILD_ID=$SOURCE_DIGEST
WORKDIR /app
COPY --from=build /out/ ./

# Both are written to: identity, permissions and routes are edited through the management tools,
# which is the reason to run this headless at all. Mount them, or they live and die with the
# container — a hub that forgets every key it issued on restart is worse than one that will not start.
ENV MCPHUB_CONFIG_DIR=/config
ENV MCPHUB_DATA_DIR=/data
ENV MCPHUB_PROXY_BIND=0.0.0.0
ENV MCPHUB_PROXY_PORT=5800
ENV MCPHUB_ROUTER_BIND=0.0.0.0
ENV MCPHUB_ROUTER_PORT=5801
RUN mkdir -p /config /data && chown -R $APP_UID:$APP_UID /config /data
VOLUME ["/config", "/data"]

USER $APP_UID
# The proxy and the Router. Both are declared; which actually binds is MCPHUB_PROXY_ENABLED and
# MCPHUB_ROUTER_ENABLED, and publishing a port nothing is listening on is harmless.
EXPOSE 5800 5801
HEALTHCHECK --interval=30s --timeout=10s --start-period=20s --retries=3 CMD ["dotnet", "MCPHub.Server.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "MCPHub.Server.dll"]
