# Reaches the stages by ssh, docker and kubernetes (ADR 0043). Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props global.json ./
COPY tools/warnings.props tools/
COPY src/ src/
RUN dotnet publish src/AgentFlowCode.AgentHost/AgentFlowCode.AgentHost.csproj -c Release -o /app/publish

FROM docker:28-cli AS docker
FROM registry.k8s.io/kubectl:v1.34.3 AS kubectl

FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY --from=docker /usr/local/bin/docker /usr/local/bin/docker
COPY --from=docker /usr/local/libexec/docker/cli-plugins /usr/local/libexec/docker/cli-plugins
COPY --from=kubectl /bin/kubectl /usr/local/bin/kubectl
COPY docker/stages/ssh /usr/local/bin/ssh
# An empty volume takes owner and mode from the container that starts first, so
# all three images agree on them.
RUN apt-get update \
    && apt-get install -y --no-install-recommends openssh-client git make \
    && rm -rf /var/lib/apt/lists/* \
    && git config --system --add safe.directory '*' \
    && chmod 755 /usr/local/bin/ssh \
    && mkdir -p /work/trees /work/repos /work/stages /state \
    && chown app:1700 /work/trees && chmod 2711 /work/trees && chown app:app /work/repos && chmod 711 /work/repos \
    && chown app:app /work/stages /state && chmod 750 /work/stages && chmod 700 /state
COPY --from=build /app/publish /app
WORKDIR /app
USER app
ENV Stages__RunHere=true \
    Stages__Socket=/work/stages/stages.sock \
    Stages__StateDirectory=/state \
    Stages__WorktreeRoot=/work/trees \
    DOTNET_EnableDiagnostics=0
ENTRYPOINT ["dotnet", "/app/AgentFlowCode.AgentHost.dll"]
