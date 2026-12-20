# Node image provides the Node.js binary; the .NET ASP.NET runtime image provides
# the runtime for the bundled Quaxly.Party match host (friend battles / matchmaking).
FROM node:22-bookworm-slim AS nodebin

FROM mcr.microsoft.com/dotnet/aspnet:10.0

LABEL org.opencontainers.image.title="PTCGL LAN Server" \
      org.opencontainers.image.description="Self-hosted LAN/community server for Pokemon TCG Live (account, services, content, authoritative match host)" \
      org.opencontainers.image.source="https://github.com/hanlu1215/PTCGL-ModDev" \
      org.opencontainers.image.licenses="GPL-3.0"

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates libstdc++6 \
    && rm -rf /var/lib/apt/lists/*

USER 0

COPY --from=nodebin /usr/local/bin/node /usr/bin/node

WORKDIR /app
RUN mkdir -p /app/data

COPY server/package.json ./package.json
COPY server/src ./src
COPY server/seed ./seed
COPY server/config.example.json ./config.example.json
COPY party ./party

ENV NODE_ENV=production \
    PATH="/usr/share/dotnet:/usr/local/bin:/usr/local/sbin:/usr/sbin:/usr/bin:/sbin:/bin" \
    DOTNET_ROOT=/usr/share/dotnet \
    PTCGL_LAN_CONFIG=/app/config.json \
    PTCGL_LAN_DATA_DIR=/app/data \
    PTCGL_LAN_PORT=8080 \
    PTCGL_LAN_PARTY_DIR=/app/party \
    PTCGL_LAN_INTERNAL_PORT=19242 \
    RAINIER_DATA_PATH=/app/rainier-data \
    RAINIER_ASSEMBLY_PATH=/opt/rainier.assembly

EXPOSE 8080/tcp
EXPOSE 47820/udp

HEALTHCHECK --interval=30s --timeout=3s --start-period=120s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PTCGL_LAN_PORT||8080)+'/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"

CMD ["node", "src/index.js"]
