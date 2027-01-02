# The only way out of the network of the agents (ADR 0038).
FROM alpine:3.22
# The control writes the hosts an administrator allowed (ADR 0072); its user is 1654.
RUN apk add --no-cache squid && mkdir -p /etc/squid/conf.d /etc/squid/hosts && touch /etc/squid/conf.d/none.conf \
    && chown 1654:1654 /etc/squid/hosts
COPY docker/agents/squid.conf docker/agents/allowed-hosts.txt /etc/squid/
COPY docker/agents/proxy-start /usr/local/bin/
RUN chmod 755 /usr/local/bin/proxy-start
USER squid
ENTRYPOINT ["proxy-start"]
