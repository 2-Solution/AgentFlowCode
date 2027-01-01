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
COPY src/AgentFlowCode.Web/AgentFlowCode.Web.csproj src/AgentFlowCode.Web/
RUN dotnet restore src/AgentFlowCode.Web/AgentFlowCode.Web.csproj

# Then the sources.
COPY src/ src/
# Publish WITH restore: restoring against only the csproj files (the cache
# pre-step above) and then publishing with --no-restore leaves the Blazor
# framework static web assets (_framework/blazor.web.js) unresolved — the
# browser gets a 404, the SignalR circuit never connects and every button
# on every page does nothing (observed 2027-01-01).
RUN dotnet publish src/AgentFlowCode.Web/AgentFlowCode.Web.csproj \
    -c Release -o /app/publish

# Runtime stage: ASP.NET runtime image (LTS), non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
# No user step: the aspnet image already ships a non-root 'app' user (uid 1654).
WORKDIR /app
COPY --from=build --chown=app:app /app/publish .
# Data Protection key directory (mounted as a named volume in compose);
# pre-created with the app user's ownership so the volume inherits it.
RUN mkdir -p /var/lib/agentflow/keys && chown app:app /var/lib/agentflow/keys
USER app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgentFlowCode.Web.dll"]