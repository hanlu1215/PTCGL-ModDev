FROM node:20-alpine

WORKDIR /app
RUN mkdir -p /app/data

COPY server/package.json ./package.json
COPY server/src ./src
COPY server/config.example.json ./config.example.json

ENV NODE_ENV=production
ENV PTCGL_LAN_CONFIG=/app/config.json
ENV PTCGL_LAN_DATA_DIR=/app/data

EXPOSE 8080/tcp
EXPOSE 47820/udp

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PTCGL_LAN_PORT||8080)+'/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"

CMD ["node", "src/index.js"]
