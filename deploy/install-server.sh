#!/usr/bin/env bash
set -euo pipefail

# WaterTube Remote — One-Click Signaling (+ optional Coturn TURN) Installer
# Usage:
#   NAT Server (e.g. RainYun 431899): sudo NO_AUTH=1 bash deploy/install-server.sh --signaling-only
#   Independent IPv4 Server:          sudo bash deploy/install-server.sh

if [[ "${EUID}" -ne 0 ]]; then
  echo "Please run as root: sudo bash deploy/install-server.sh"
  exit 1
fi

SIGNALING_ONLY=0
for arg in "$@"; do
  if [[ "$arg" == "--signaling-only" ]]; then
    SIGNALING_ONLY=1
  fi
done

APP_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PORT="${PORT:-8787}"
if [[ "${NO_AUTH:-0}" == "1" ]]; then
  SIGNAL_TOKEN=""
else
  SIGNAL_TOKEN="${SIGNAL_TOKEN:-$(tr -dc 'A-Za-z0-9' </dev/urandom | head -c 20)}"
fi
TURN_USER="${TURN_USER:-watertube}"
TURN_PASS="${TURN_PASS:-$(tr -dc 'A-Za-z0-9' </dev/urandom | head -c 20)}"
CF_TURN_TOKEN_ID="${CF_TURN_TOKEN_ID:-}"
CF_TURN_API_TOKEN="${CF_TURN_API_TOKEN:-}"
PUBLIC_IP="${PUBLIC_IP:-$(curl -4 -fsSL --max-time 4 https://api.ipify.org || hostname -I | awk '{print $1}')}"

echo "[1/4] Installing Node.js..."
export DEBIAN_FRONTEND=noninteractive
apt-get update -y
if ! command -v node >/dev/null 2>&1; then
  apt-get install -y curl ca-certificates gnupg
  curl -fsSL https://deb.nodesource.com/setup_22.x | bash -
  apt-get install -y nodejs
fi

if [[ "$SIGNALING_ONLY" == "0" ]]; then
  echo "[2/4] Installing & configuring Coturn (STUN + TURN Relay)..."
  apt-get install -y coturn
  sed -i 's/^#*TURNSERVER_ENABLED=.*/TURNSERVER_ENABLED=1/' /etc/default/coturn || true
  cat >/etc/turnserver.conf <<EOF
listening-port=3478
fingerprint
lt-cred-mech
user=${TURN_USER}:${TURN_PASS}
realm=watertube-remote
external-ip=${PUBLIC_IP}
min-port=49152
max-port=49352
no-cli
EOF
  systemctl enable coturn
  systemctl restart coturn
else
  echo "[2/4] Skipping Coturn (--signaling-only mode for NAT VPS)."
fi

echo "[3/4] Creating systemd service watertube-signaling..."
cat >/etc/systemd/system/watertube-signaling.service <<EOF
[Unit]
Description=WaterTube Remote Signaling Server
After=network.target

[Service]
Type=simple
WorkingDirectory=${APP_DIR}
Environment=PORT=${PORT}
Environment=SIGNAL_TOKEN=${SIGNAL_TOKEN}
Environment=CF_TURN_TOKEN_ID=${CF_TURN_TOKEN_ID}
Environment=CF_TURN_API_TOKEN=${CF_TURN_API_TOKEN}
ExecStart=$(command -v node) ${APP_DIR}/server/signaling-server.js
Restart=always
RestartSec=3

[Install]
WantedBy=multi-user.target
EOF

systemctl daemon-reload
systemctl enable watertube-signaling
systemctl restart watertube-signaling

echo "[4/4] Checking ufw firewall..."
if command -v ufw >/dev/null 2>&1 && ufw status | grep -q "Status: active"; then
  ufw allow "${PORT}/tcp"
  if [[ "$SIGNALING_ONLY" == "0" ]]; then
    ufw allow 3478/tcp
    ufw allow 3478/udp
    ufw allow 49152:49352/udp
  fi
fi

echo ""
echo "===================================================================="
echo "WaterTube Remote Signaling Server Ready! (Port ${PORT})"
echo "WebSocket: ws://${PUBLIC_IP}:${PORT}/ws"
echo "Token:     ${SIGNAL_TOKEN:-<none (open public)>}"
echo "===================================================================="
