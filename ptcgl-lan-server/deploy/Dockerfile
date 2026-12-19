FROM node:22-alpine

LABEL org.opencontainers.image.title="PTCGL LAN Server" \
      org.opencontainers.image.description="Self-hosted LAN/community server for Pokemon TCG Live (account, services, STOMP/WebSocket, seed data)" \
      org.opencontainers.image.source="https://github.com/hanlu1215/PTCGL-ModDev" \
      org.opencontainers.image.licenses="GPL-3.0"

WORKDIR /app
RUN mkdir -p /app/data

COPY server/package.json ./package.json
COPY server/src ./src
COPY server/seed ./seed
COPY server/config.example.json ./config.example.json

ENV NODE_ENV=production
ENV PTCGL_LAN_CONFIG=/app/config.json
ENV PTCGL_LAN_DATA_DIR=/app/data
ENV PTCGL_LAN_PORT=8080

EXPOSE 8080/tcp
EXPOSE 47820/udp

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PTCGL_LAN_PORT||8080)+'/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"

CMD ["node", "src/index.js"]
