FROM node:20-alpine

WORKDIR /app
RUN mkdir -p /app/data

COPY server/package.json ./package.json
COPY server/src ./src
COPY server/config.example.json ./config.example.json

ENV NODE_ENV=production
ENV PTCGL_LAN_CONFIG=/app/config.json

EXPOSE 8080/tcp
EXPOSE 47820/udp

CMD ["node", "src/index.js"]
