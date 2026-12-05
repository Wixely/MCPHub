# Built from the repository root:
#   docker build -f src/MCPHub.Web/Dockerfile -t mcphub-console:local .
FROM mcr.microsoft.com/dotnet/sdk:11.0.100-resolute AS build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Build.targets Directory.Packages.props NuGet.config ./
COPY src/MCPHub.Core/ src/MCPHub.Core/
COPY src/MCPHub.Processes/ src/MCPHub.Processes/
COPY src/MCPHub.Proxy/ src/MCPHub.Proxy/
COPY src/MCPHub.Web/ src/MCPHub.Web/
RUN dotnet publish src/MCPHub.Web/MCPHub.Web.csproj -c Release -o /out \
    --no-self-contained -p:UseAppHost=false -p:DebugType=none -p:DebugSymbols=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-resolute AS runtime
WORKDIR /app
COPY --from=build /out/ ./

# The hub's MCP endpoint. The console holds no key of its own: an operator signs in with a hub user's
# key, which travels in the sign-in cookie encrypted with the Data Protection keys kept in /keys.
# Without that volume a restart regenerates them and signs everyone out, which is safe but tiresome.
ENV MCPHUB_URL=http://mcphub:5800/mcp
ENV MCPHUB_WEB_KEYS_DIR=/keys
ENV ASPNETCORE_HTTP_PORTS=8080
RUN mkdir -p /keys && chown -R $APP_UID:$APP_UID /keys
VOLUME ["/keys"]

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "MCPHub.Web.dll"]
