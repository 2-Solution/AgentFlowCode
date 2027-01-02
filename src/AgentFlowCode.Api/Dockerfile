# Build stage: .NET 10 SDK (LTS). Build context is the repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first so `dotnet restore` stays cacheable.
COPY Directory.Build.props global.json ./
COPY tools/warnings.props tools/
COPY src/AgentFlowCode.Domain/AgentFlowCode.Domain.csproj src/AgentFlowCode.Domain/
COPY src/AgentFlowCode.Application/AgentFlowCode.Application.csproj src/AgentFlowCode.Application/
COPY src/AgentFlowCode.Infrastructure/AgentFlowCode.Infrastructure.csproj src/AgentFlowCode.Infrastructure/
COPY src/AgentFlowCode.Migrations.Sqlite/AgentFlowCode.Migrations.Sqlite.csproj src/AgentFlowCode.Migrations.Sqlite/
COPY src/AgentFlowCode.Migrations.Npgsql/AgentFlowCode.Migrations.Npgsql.csproj src/AgentFlowCode.Migrations.Npgsql/
COPY src/AgentFlowCode.Migrations.SqlServer/AgentFlowCode.Migrations.SqlServer.csproj src/AgentFlowCode.Migrations.SqlServer/
COPY src/AgentFlowCode.Migrations.MySql/AgentFlowCode.Migrations.MySql.csproj src/AgentFlowCode.Migrations.MySql/
COPY src/AgentFlowCode.Api/AgentFlowCode.Api.csproj src/AgentFlowCode.Api/
RUN dotnet restore src/AgentFlowCode.Api/AgentFlowCode.Api.csproj

# Then the sources.
COPY src/ src/
# Publish WITH restore (see the Web Dockerfile): publishing --no-restore on
# top of the csproj-only pre-restore left Blazor framework static web
# assets unresolved; the API does not serve them today, but the sequence
# stays fragile.
RUN dotnet publish src/AgentFlowCode.Api/AgentFlowCode.Api.csproj \
    -c Release -o /app/publish

# Runtime stage: ASP.NET runtime image (LTS), non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends acl curl git openssh-client \
    && rm -rf /var/lib/apt/lists/* \
    && git config --system --add safe.directory '*' \
    && mkdir -p /work/trees /work/repos /work/socket /work/stages /work/results /work/hosts /var/lib/agentflow/keys \
    && chown app:app /var/lib/agentflow/keys && chmod 700 /var/lib/agentflow/keys \
    && chown app:1700 /work/trees && chmod 2711 /work/trees \
    && chown app:app /work/repos && chmod 711 /work/repos \
    && chown 0:app /work/socket && chmod 2750 /work/socket \
    && chown app:app /work/stages /work/results && chmod 750 /work/stages /work/results \
    && chown app:app /work/hosts && chmod 755 /work/hosts
# No user step: the aspnet image already ships a non-root 'app' user (uid 1654).
WORKDIR /app
COPY --from=build --chown=app:app /app/publish .
USER app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
# The agents in their own container write the same worktrees through a group (ADR 0038).
ENTRYPOINT ["/bin/sh", "-c", "umask 002 && exec dotnet AgentFlowCode.Api.dll"]
