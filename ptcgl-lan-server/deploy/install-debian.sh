#!/usr/bin/env bash
# Debian 12 (Bookworm) / Debian 11 install script for PTCGL LAN Server (systemd, no Docker).
# Usage: sudo bash deploy/install-debian.sh [port]
set -euo pipefail

PORT="${1:-8080}"
ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
APP_DIR="/opt/ptcgl-lan-server"
ETC_DIR="/etc/ptcgl-lan"
STATE_DIR="/var/lib/ptcgl-lan"

if [[ $EUID -ne 0 ]]; then
  echo "Please run as root (sudo)." >&2
  exit 1
fi

if ! command -v node >/dev/null 2>&1; then
  echo "[1/5] Installing Node.js from Debian repositories..."
  apt-get update
  apt-get install -y nodejs ca-certificates
else
  echo "[1/5] Node.js found: $(node --version)"
fi

NODE_MAJOR="$(node -p "process.versions.node.split('.')[0]")"
if [[ "$NODE_MAJOR" -lt 18 ]]; then
  echo "Node.js >= 18 is required (found $(node --version))." >&2
  exit 1
fi

echo "[2/5] Copying server files to $APP_DIR..."
install -d "$APP_DIR/server" "$ETC_DIR" "$STATE_DIR"
cp -a "$ROOT_DIR/server/package.json" "$ROOT_DIR/server/src" "$ROOT_DIR/server/seed" "$APP_DIR/server/"
cp -a "$ROOT_DIR/server/config.example.json" "$APP_DIR/server/config.example.json"

if ! id -u ptcgl-lan >/dev/null 2>&1; then
  useradd --system --home "$STATE_DIR" --shell /usr/sbin/nologin ptcgl-lan
fi

if [[ ! -f "$ETC_DIR/config.json" ]]; then
  echo "[3/5] Writing default config $ETC_DIR/config.json (port $PORT)..."
  sed -e "s/\"port\": 8080/\"port\": $PORT/" -e "s#\"dataDir\": \"./data\"#\"dataDir\": \"$STATE_DIR\"#" "$ROOT_DIR/server/config.example.json" > "$ETC_DIR/config.json"
else
  echo "[3/5] Keeping existing $ETC_DIR/config.json"
fi

echo "[4/5] Installing systemd unit..."
cp -a "$ROOT_DIR/deploy/ptcgl-lan-server.service" /etc/systemd/system/ptcgl-lan-server.service
chown -R root:root "$APP_DIR" "$ETC_DIR"
chown -R ptcgl-lan:ptcgl-lan "$STATE_DIR"
chmod 750 "$STATE_DIR"

echo "[5/5] Enabling and starting service..."
systemctl daemon-reload
systemctl enable --now ptcgl-lan-server.service
systemctl --no-pager --full status ptcgl-lan-server.service || true

IP="$(hostname -I 2>/dev/null | awk '{print $1}')"
echo
echo "PTCGL LAN Server installed."
echo "  services.json : http://${IP:-<nas-ip>}:${PORT}/services.json"
echo "  health        : http://${IP:-<nas-ip>}:${PORT}/health"
echo "  config        : $ETC_DIR/config.json"
echo "  logs          : journalctl -u ptcgl-lan-server -f"
echo "Note: the game client requires HTTPS/WSS outside loopback; configure tls.certFile/tls.keyFile and publicUrl for real clients."
