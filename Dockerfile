# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ContinenteSigaMcp.slnx ./
COPY src/ContinenteSiga.McpServer/ContinenteSiga.McpServer.csproj src/ContinenteSiga.McpServer/
RUN dotnet restore src/ContinenteSiga.McpServer/ContinenteSiga.McpServer.csproj

COPY src/ContinenteSiga.McpServer/ src/ContinenteSiga.McpServer/
RUN dotnet publish src/ContinenteSiga.McpServer/ContinenteSiga.McpServer.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
LABEL org.opencontainers.image.source="https://github.com/supertx2/continente-siga-mcp" \
      org.opencontainers.image.description="Unofficial MCP server for Continente Siga shopping lists, in-store prices, frequent products, promotions, and coupons." \
      org.opencontainers.image.licenses="MIT" \
      io.modelcontextprotocol.server.name="io.github.supertx2/continente-siga-mcp"

WORKDIR /app

# Create private writable data directory for persisted Siga session & OAuth state
RUN mkdir -p /app/data && chown -R app:app /app/data && chmod 700 /app/data

COPY --from=build /app/publish ./

USER app

ENV ASPNETCORE_URLS=http://+:8080 \
    SIGA_DATA_DIR=/app/data \
    SIGA_DEFAULT_STORE_ID=15

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD ["dotnet", "/app/continente-siga-mcp.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "/app/continente-siga-mcp.dll"]
CMD ["serve"]
