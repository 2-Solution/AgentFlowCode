# The only way out of the network of the agents (ADR 0038).
FROM alpine:3.22
RUN apk add --no-cache squid
COPY docker/agents/squid.conf docker/agents/allowed-hosts.txt /etc/squid/
USER squid
ENTRYPOINT ["squid", "-N", "-f", "/etc/squid/squid.conf"]
