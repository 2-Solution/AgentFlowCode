# The container of the coding agents (ADR 0038). Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props global.json ./
COPY tools/warnings.props tools/
COPY src/ src/
RUN dotnet publish src/AgentFlowCode.AgentHost/AgentFlowCode.AgentHost.csproj -c Release -o /app/publish

FROM node:24-trixie-slim AS node

# The SDK, not only the runtime: check steps build and test projects. Add the
# tools your repositories need here.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS agents
ARG CLAUDE_VERSION=2.1.358
ARG CODEX_VERSION=0.180.0
ARG COPILOT_VERSION=1.0.129
ARG GEMINI_VERSION=0.74.1
ARG OPENCODE_VERSION=1.19.6
ARG PLAYWRIGHT_VERSION=1.57.0
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules/npm /usr/local/lib/node_modules/npm
RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm \
    && ln -s ../lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx \
    && apt-get update \
    && apt-get install -y --no-install-recommends acl git make python3 python3-venv ripgrep \
    && rm -rf /var/lib/apt/lists/* \
    && npm install -g --no-fund --no-audit \
        @anthropic-ai/claude-code@${CLAUDE_VERSION} @openai/codex@${CODEX_VERSION} @github/copilot@${COPILOT_VERSION} \
        @google/gemini-cli@${GEMINI_VERSION} opencode-ai@${OPENCODE_VERSION} \
    && git config --system --add safe.directory '*'

# A browser for end-to-end tests (ADR 0044). A project with another version of
# Playwright loads its own through the proxy.
ENV PLAYWRIGHT_BROWSERS_PATH=/opt/browsers
RUN npx --yes playwright@${PLAYWRIGHT_VERSION} install --with-deps chromium \
    && chmod -R a+rX /opt/browsers && rm -rf /root/.npm /var/lib/apt/lists/*

# One system user per agent, so none reads the sign-in of another, and one for
# the commands of check steps. Group 1700 may write the files of a worktree whose
# directory lets the program in; that is a group number per run (ADR 0050).
RUN groupadd -g 1700 worktrees \
    && mkdir -p /work/trees /work/repos /work/socket /homes \
    && chown 1654:1700 /work/trees && chmod 2711 /work/trees \
    && chown 1654:1654 /work/repos && chmod 711 /work/repos \
    && chown 0:1654 /work/socket && chmod 2750 /work/socket \
    && i=1701; for name in claude codex copilot checks gemini opencode; do \
        useradd -u $i -g 1700 -M -d /homes/$name -s /bin/sh agent-$name \
        && mkdir /homes/$name && chown $i:1700 /homes/$name && chmod 700 /homes/$name; i=$((i+1)); done

COPY --from=build /app/publish /app
COPY docker/agents/agent-login docker/agents/agent-homes docker/agents/confine /usr/local/bin/
# Gemini CLI takes locked settings only from a directory of root (ADR 0049).
COPY docker/agents/gemini/ /usr/local/share/agentflowcode/gemini/
RUN chmod 755 /usr/local/bin/agent-login /usr/local/bin/agent-homes /usr/local/bin/confine && chmod -R u=rwX,go=rX /usr/local/share/agentflowcode
WORKDIR /app
ENV CodingAgents__Enabled=true \
    CodingAgents__UseBubblewrap=false \
    CodingAgents__Socket=/work/socket/agents.sock \
    CodingAgents__WorktreeRoot=/work/trees \
    CodingAgents__HomeRoot=/homes \
    CodingAgents__WriteGroupId=1700 \
    CodingAgents__CheckUserId=1704 \
    CodingAgents__Harnesses__claude__Command=/usr/local/bin/claude \
    CodingAgents__Harnesses__claude__UserId=1701 \
    CodingAgents__Harnesses__claude__PassEnvironment__0=ANTHROPIC_API_KEY \
    CodingAgents__Harnesses__claude__PassEnvironment__1=CLAUDE_CODE_OAUTH_TOKEN \
    CodingAgents__Harnesses__claude__KeyVariables__0=ANTHROPIC_API_KEY \
    CodingAgents__Harnesses__claude__KeyVariables__1=CLAUDE_CODE_OAUTH_TOKEN \
    CodingAgents__Harnesses__codex__Command=/usr/local/bin/codex \
    CodingAgents__Harnesses__codex__UserId=1702 \
    CodingAgents__Harnesses__codex__PassEnvironment__0=CODEX_API_KEY \
    CodingAgents__Harnesses__codex__PassEnvironment__1=LOCALAI_API_KEY \
    CodingAgents__Harnesses__codex__KeyVariables__0=CODEX_API_KEY \
    CodingAgents__Harnesses__copilot__Command=/usr/local/bin/copilot \
    CodingAgents__Harnesses__copilot__UserId=1703 \
    CodingAgents__Harnesses__copilot__PassEnvironment__0=COPILOT_GITHUB_TOKEN \
    CodingAgents__Harnesses__copilot__KeyVariables__0=COPILOT_GITHUB_TOKEN \
    CodingAgents__Harnesses__gemini__Command=/usr/local/bin/gemini \
    CodingAgents__Harnesses__gemini__UserId=1705 \
    CodingAgents__Harnesses__gemini__PassEnvironment__0=GEMINI_API_KEY \
    CodingAgents__Harnesses__gemini__KeyVariables__0=GEMINI_API_KEY \
    CodingAgents__Harnesses__opencode__Command=/usr/local/bin/opencode \
    CodingAgents__Harnesses__opencode__UserId=1706 \
    CodingAgents__Harnesses__opencode__BaseUrlKeyVariable=LOCALAI_API_KEY \
    DOTNET_EnableDiagnostics=0 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DISABLE_AUTOUPDATER=1
# Root only to change into the users above; compose takes every other right away.
ENTRYPOINT ["/bin/sh", "-c", "agent-homes; umask 002 && exec dotnet /app/AgentFlowCode.AgentHost.dll"]

# A runner on a machine of its own (ADR 0060). It keeps the code itself, so the
# directories belong to it; the agents still get in by the group of their run only.
FROM agents AS runner
RUN mkdir -p /work/repos /var/lib/agentflow-runner \
    && chown 0:1700 /work/trees && chmod 2711 /work/trees \
    && chown 0:0 /work/repos /var/lib/agentflow-runner && chmod 711 /work/repos && chmod 700 /var/lib/agentflow-runner
ENV CodingAgents__CloneRoot=/work/repos Runner__StateDirectory=/var/lib/agentflow-runner

# Without a target: the runner next to the control.
FROM agents
