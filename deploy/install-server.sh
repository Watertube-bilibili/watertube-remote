#!/usr/bin/env bash
# Linux VPS provisioning. No passwords are stored in the source or package.
set -euo pipefail
umask 077
die() { printf '%s\n' "$*" >&2; exit 1; }

[[ $EUID == 0 ]] || die 'Run as root on the target Linux VPS.'
[[ $(uname -s) == Linux ]] || die 'This installer requires Linux.'
SIGNAL_ONLY=0
case "$*" in
  --signaling-only) SIGNAL_ONLY=1 ;;
  '') ;;
  *) die 'Usage: bash deploy/install-server.sh [--signaling-only]' ;;
esac
[[ -z ${NO_AUTH:-} ]] || die 'NO_AUTH is no longer supported.'
DOMAIN=${DOMAIN:-}
PORT=${PORT:-8787}
STUN_URL=${STUN_URL:-}
TLS_CERT_FILE=${TLS_CERT_FILE:-}
TLS_KEY_FILE=${TLS_KEY_FILE:-}
PUBLIC_IP=${PUBLIC_IP:-}
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEST=/etc/watertube-remote
[[ $DOMAIN =~ ^[a-zA-Z0-9][a-zA-Z0-9.-]*\.[a-zA-Z]{2,}$ ]] || die 'Set DOMAIN to the public DNS name.'
[[ $PORT =~ ^[1-9][0-9]{3,4}$ ]] && (( PORT >= 1024 && PORT <= 65535 )) || die 'Invalid internal PORT.'
if [[ -n $STUN_URL ]]; then
  [[ $STUN_URL =~ ^stun:[a-zA-Z0-9.-]+:([1-9][0-9]{0,4})$ ]] && (( BASH_REMATCH[1] < 65536 )) || die 'Invalid STUN_URL.'
fi
if (( ! SIGNAL_ONLY )); then
  [[ $PUBLIC_IP =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]] || die 'Provide the public interface IPv4 as PUBLIC_IP or use --signaling-only.'
  for octet in ${PUBLIC_IP//./ }; do (( 10#$octet <= 255 )) || die 'Invalid PUBLIC_IP.'; done
  ip -4 -o address show | grep -F " $PUBLIC_IP/" >/dev/null || die 'Use --signaling-only for a VPS without a public IPv4 assigned to a local interface.'
fi
PROFILES=proxy
BIND=127.0.0.1
if [[ -n $TLS_CERT_FILE || -n $TLS_KEY_FILE ]]; then
  [[ -f $TLS_CERT_FILE && -f $TLS_KEY_FILE ]] || die 'Set both TLS_CERT_FILE and TLS_KEY_FILE.'
  openssl x509 -in "$TLS_CERT_FILE" -noout -checkend 0 >/dev/null || die 'Certificate is invalid or expired.'
  openssl x509 -in "$TLS_CERT_FILE" -noout -checkhost "$DOMAIN" | grep -F 'does match certificate' >/dev/null || die 'Certificate must cover DOMAIN.'
  [[ $(openssl x509 -in "$TLS_CERT_FILE" -pubkey -noout) == "$(openssl pkey -in "$TLS_KEY_FILE" -passin pass: -pubout)" ]] || die 'Certificate and private key do not match.'
  PROFILES=
  BIND=0.0.0.0
fi
docker compose version >/dev/null
docker info >/dev/null
if [[ -f $DEST/.env ]]; then
  # A profile switch can otherwise leave an old listener running.
  OLD_PROFILES=$(sed -n 's/^COMPOSE_PROFILES=//p' "$DEST/.env")
  OLD_DOMAIN=$(sed -n 's/^DOMAIN=//p' "$DEST/.env")
  [[ $OLD_DOMAIN == "$DOMAIN" ]] || die 'Existing deployment uses a different domain. Review /etc/watertube-remote before changing it.'
fi
if (( ! SIGNAL_ONLY )); then PROFILES="${PROFILES:+$PROFILES,}turn"; fi
if [[ -f $DEST/.env && $OLD_PROFILES != "$PROFILES" ]]; then
  die 'Deployment mode changed. Stop the old stack with docker compose down and review .env before changing profiles.'
fi

# Only the specific service account can read each bind-mounted secret.
install -d -m 0700 "$DEST"
install -d -m 0755 "$DEST/app" "$DEST/app/server"
install -d -m 0750 -g 1000 "$DEST/signal"
install -m 0644 "$ROOT/package.json" "$DEST/app/"
install -m 0644 "$ROOT/server/"{signaling-server,tiny-ws,ice-servers}.js "$DEST/app/server/"
install -m 0600 "$ROOT/deploy/"{compose.yaml,Caddyfile} "$DEST/"
cd "$DEST"
if [[ -f signal/server.env ]]; then
  SIGNAL_TOKEN=$(sed -n 's/^SIGNAL_TOKEN=//p' signal/server.env)
  TURN_SECRET=$(sed -n 's/^TURN_SECRET=//p' signal/server.env)
fi
SIGNAL_TOKEN=${SIGNAL_TOKEN:-$(openssl rand -hex 32)}
[[ $SIGNAL_TOKEN =~ ^[A-Za-z0-9_-]{32,256}$ ]] || die 'Signal token must contain 32–256 URL-safe characters.'
if (( ! SIGNAL_ONLY )); then
  TURN_SECRET=${TURN_SECRET:-$(openssl rand -hex 32)}
  [[ $TURN_SECRET =~ ^[A-Za-z0-9_-]{32,256}$ && $TURN_SECRET != "$SIGNAL_TOKEN" ]] || die 'Invalid or reused TURN secret.'
  cat >turnserver.conf <<EOF
listening-port=3478
listening-ip=$PUBLIC_IP
relay-ip=$PUBLIC_IP
realm=$DOMAIN
fingerprint
use-auth-secret
static-auth-secret=$TURN_SECRET
min-port=49152
max-port=49352
total-quota=48
user-quota=4
no-cli
no-tls
no-dtls
no-tcp
no-tcp-relay
no-multicast-peers
denied-peer-ip=0.0.0.0-0.255.255.255
denied-peer-ip=10.0.0.0-10.255.255.255
denied-peer-ip=100.64.0.0-100.127.255.255
denied-peer-ip=127.0.0.0-127.255.255.255
denied-peer-ip=169.254.0.0-169.254.255.255
denied-peer-ip=172.16.0.0-172.31.255.255
denied-peer-ip=192.168.0.0-192.168.255.255
denied-peer-ip=::1
denied-peer-ip=fc00::-fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff
denied-peer-ip=fe80::-febf:ffff:ffff:ffff:ffff:ffff:ffff:ffff
EOF
  chgrp 65534 turnserver.conf
  chmod 0640 turnserver.conf
fi

{
  printf 'PORT=%s\nBIND_HOST=%s\nSIGNAL_TOKEN=%s\nSTUN_URL=%s\n' "$PORT" "$BIND" "$SIGNAL_TOKEN" "$STUN_URL"
  if (( ! SIGNAL_ONLY )); then
    printf 'TURN_HOST=%s\nTURN_SECRET=%s\n' "$PUBLIC_IP" "$TURN_SECRET"
  fi
  if [[ -n $TLS_CERT_FILE ]]; then
    install -m 0640 -g 1000 "$TLS_CERT_FILE" signal/fullchain.pem
    install -m 0640 -g 1000 "$TLS_KEY_FILE" signal/key.pem
    printf 'TLS_CERT_FILE=/run/wt/fullchain.pem\nTLS_KEY_FILE=/run/wt/key.pem\n'
  fi
} >signal/server.env
chgrp 1000 signal/server.env
chmod 0640 signal/server.env
printf 'DOMAIN=%s\nPORT=%s\nCOMPOSE_PROFILES=%s\n' "$DOMAIN" "$PORT" "$PROFILES" >.env
unset COMPOSE_PROFILES
docker compose config --quiet
docker compose up -d --force-recreate --wait --wait-timeout 90
printf 'Verify HTTPS on %s using the public port. Read SIGNAL_TOKEN locally from %s/signal/server.env.\n' "$DOMAIN" "$DEST"
