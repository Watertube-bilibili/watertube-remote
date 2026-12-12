#!/usr/bin/env bash
# Ubuntu 24.04, one mapped TCP port, no domain or container runtime.
# sudo PUBLIC_IP=203.0.113.10 PUBLIC_PORT=40767 bash deploy/install-nat.sh
# Use the VPS provider's actual public address. Clients must pin CERT_SHA256.
# Reruns preserve the token and certificate. RENEW_TLS=1 issues a new pin.
set +x
set -euo pipefail
umask 077
export PATH=/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
unset NODE_OPTIONS NODE_PATH SIGNAL_TOKEN TOKEN
fail() { printf 'WaterTube: %s\n' "$*" >&2; exit 1; }

[[ $EUID == 0 && -d /run/systemd/system ]] || fail 'Run as root on a systemd host.'
[[ $# == 0 ]] || fail 'Set PUBLIC_IP and PUBLIC_PORT in the environment.'
for tool in openssl systemctl ss runuser flock useradd getent; do
  command -v "$tool" >/dev/null || fail "Required tool missing: $tool"
done
exec 9>/run/watertube-nat-install.lock
flock -n 9 || fail 'Another installation is in progress.'

ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)
NODE_BIN=${NODE_BIN:-$(command -v node || true)}
PUBLIC_IP=${PUBLIC_IP:-}
PORT=${PORT:-8787}
PUBLIC_PORT=${PUBLIC_PORT:-40767}
RENEW_TLS=${RENEW_TLS:-0}
UNIT=watertube-signaling.service
UNIT_FILE=/etc/systemd/system/$UNIT
CFG=/etc/watertube-nat
BASE=/opt/watertube-nat
ACCOUNT=watertube-nat
[[ $NODE_BIN =~ ^/(opt|usr)/[a-zA-Z0-9_./+-]+/node$ && -x $NODE_BIN ]] ||
  fail 'Install Node.js 20+ under /usr or /opt, or specify NODE_BIN.'
[[ $PUBLIC_IP =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]] || fail 'Set PUBLIC_IP to an IPv4 address.'
for octet in ${PUBLIC_IP//./ }; do
  [[ $octet == 0 || $octet != 0* ]] && (( 10#$octet <= 255 )) || fail 'Use canonical IPv4 notation.'
done
[[ $PORT =~ ^[1-9][0-9]{3,4}$ ]] && (( PORT >= 1024 && PORT <= 65535 )) || fail 'Invalid internal PORT.'
[[ $PUBLIC_PORT =~ ^[1-9][0-9]{0,4}$ ]] && (( PUBLIC_PORT <= 65535 )) || fail 'Invalid PUBLIC_PORT.'
[[ $RENEW_TLS == 0 || $RENEW_TLS == 1 ]] || fail 'Invalid RENEW_TLS flag.'
for src in package.json server/{signaling-server,tiny-ws,ice-servers}.js; do
  [[ -f $ROOT/$src && ! -L $ROOT/$src ]] || fail "Missing distribution file: $src"
done

# Only replace a recognizable WaterTube unit. Never kill an unknown listener.
OLD=0
ACTIVE=0
ENABLED=0
PID=0
if ! load=$(systemctl show "$UNIT" -p LoadState --value); then
  [[ $load == not-found ]] || fail 'Cannot read the current systemd unit state.'
fi
if [[ $load != not-found || -e $UNIT_FILE || -L $UNIT_FILE ]]; then
  [[ $load == loaded && -f $UNIT_FILE && ! -L $UNIT_FILE &&
     $(systemctl show "$UNIT" -p FragmentPath --value) == "$UNIT_FILE" &&
     -z $(systemctl show "$UNIT" -p DropInPaths --value) ]] ||
    fail 'Existing unit is not a plain local service. No changes made.'
  grep -Fxq 'Description=WaterTube Remote Signaling Server' "$UNIT_FILE" ||
    fail 'Unrecognized service description. No changes made.'
  WD=$(sed -n 's/^WorkingDirectory=//p' "$UNIT_FILE")
  CMD=$(sed -n 's/^ExecStart=//p' "$UNIT_FILE")
  [[ $WD == /* && $CMD =~ ^/[a-zA-Z0-9_./+-]+/node[[:space:]] &&
     $CMD == *" $WD/server/signaling-server.js" && -f $WD/server/signaling-server.js ]] ||
    fail 'Unrecognized WaterTube service command. No changes made.'
  case $(systemctl show "$UNIT" -p ActiveState --value) in
    active) ACTIVE=1; PID=$(systemctl show "$UNIT" -p MainPID --value) ;;
    inactive|failed) ;;
    *) fail 'Service is in transition. Retry later.' ;;
  esac
  case $(systemctl show "$UNIT" -p UnitFileState --value) in
    enabled) ENABLED=1 ;;
    disabled) ;;
    *) fail 'Unsupported unit enablement state. No changes made.' ;;
  esac
  OLD=1
fi

check_listener() {
  local sockets row
  sockets=$(ss -H -ltnp "sport = :$PORT")
  [[ -n $sockets ]] || return 0
  (( ACTIVE && PID > 0 )) || fail "TCP $PORT is already in use. No listener stopped."
  while IFS= read -r row; do
    [[ $row == *"pid=$PID,"* && ${row//pid=$PID,/} != *pid=* ]] ||
      fail "TCP $PORT has an unrelated listener. No listener stopped."
  done <<<"$sockets"
}
check_listener

# Refuse to follow links or overwrite an unrelated deployment's credentials.
for path in "$BASE" "$CFG"; do
  if [[ -e $path || -L $path ]]; then
    [[ -d $path && ! -L $path && $(stat -c %u "$path") == 0 && -f $path/.watertube-nat ]] ||
      fail "Unrecognized installation directory: $path"
  fi
done
PRIOR_CFG=0
if [[ -e $CFG/server.env ]]; then
  for name in server.env tls.crt tls.key; do
    [[ -f $CFG/$name && ! -L $CFG/$name ]] || fail 'Incomplete existing TLS configuration.'
  done
  TOKEN=$(sed -n 's/^SIGNAL_TOKEN=//p' "$CFG/server.env")
  [[ $TOKEN =~ ^[0-9a-f]{64}$ ]] || fail 'Existing server token is missing or damaged.'
  STUN_URL=${STUN_URL-$(sed -n 's/^STUN_URL=//p' "$CFG/server.env")}
  PRIOR_CFG=1
else
  [[ ! -e $CFG/tls.crt && ! -e $CFG/tls.key ]] || fail 'Existing TLS files have no matching environment.'
  TOKEN=$(openssl rand -hex 32)
fi
STUN_URL=${STUN_URL:-}
if [[ -n $STUN_URL ]]; then
  [[ $STUN_URL =~ ^stun:[a-zA-Z0-9.-]+:([1-9][0-9]{0,4})$ ]] &&
    (( BASH_REMATCH[1] <= 65535 )) || fail 'Invalid STUN_URL.'
fi

if ! getent passwd "$ACCOUNT" >/dev/null; then
  useradd --system --user-group --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin "$ACCOUNT"
fi
[[ $(id -u "$ACCOUNT") -gt 0 && $(id -u "$ACCOUNT") -lt 1000 &&
   $(id -Gn "$ACCOUNT") == "$ACCOUNT" &&
   $(getent passwd "$ACCOUNT" | cut -d: -f6-7) == /nonexistent:/usr/sbin/nologin &&
   -z $(getent group "$ACCOUNT" | cut -d: -f4) ]] || fail 'Unsafe or conflicting service account.'

install -d -m 0750 -o root -g "$ACCOUNT" "$BASE"
touch "$BASE/.watertube-nat"
APP=$(mktemp -d "$BASE/release.XXXXXXXX")
WORK=$APP/stage
chgrp "$ACCOUNT" "$APP"
chmod 0750 "$APP"
install -d -m 0750 -g "$ACCOUNT" "$APP/server" "$WORK"
install -m 0640 -g "$ACCOUNT" "$ROOT/package.json" "$APP/"
install -m 0640 -g "$ACCOUNT" "$ROOT/server/"{signaling-server,tiny-ws,ice-servers}.js "$APP/server/"
cd "$APP"
run_limited() {
  runuser -u "$ACCOUNT" -- env -i PATH=/usr/bin:/bin "$NODE_BIN" "$@"
}
run_limited -e 'process.exit(Number(process.versions.node.split(".")[0]) < 20 ? 1 : 0)' ||
  fail 'The service account needs access to Node.js 20 or later.'

SWITCH=0
BACKUP=
finish() {
  local status=$?
  trap - EXIT INT TERM HUP
  set +e
  if (( SWITCH )); then
    printf 'Health check or switch failed. Restoring previous service. Backup: %s\n' "$BACKUP" >&2
    systemctl stop "$UNIT" >/dev/null 2>&1
    if (( ! ENABLED )); then systemctl disable "$UNIT" >/dev/null 2>&1; fi
    if (( OLD )); then cp -p "$BACKUP/$UNIT" "$UNIT_FILE"; else rm -f -- "$UNIT_FILE"; fi
    if (( PRIOR_CFG )); then
      cp -p "$BACKUP/"{server.env,tls.crt,tls.key} "$CFG/"
    else
      rm -f -- "$CFG/"{server.env,tls.crt,tls.key}
    fi
    systemctl daemon-reload
    if (( ENABLED )); then systemctl enable "$UNIT" >/dev/null; fi
    if (( ACTIVE )); then systemctl start "$UNIT" || printf 'Check restoration manually.\n' >&2; fi
  fi
  rm -f -- "$WORK/"{server.env,tls.crt,tls.key,unit}
  rmdir "$WORK"
  exit "$status"
}
trap finish EXIT
trap 'exit 130' INT TERM HUP

if (( PRIOR_CFG && ! RENEW_TLS )); then
  openssl verify -verify_ip "$PUBLIC_IP" -CAfile "$CFG/tls.crt" "$CFG/tls.crt" >/dev/null ||
    fail 'IP mismatch or expired certificate. Review the address before using RENEW_TLS=1.'
  install -m 0640 -g "$ACCOUNT" "$CFG/"{tls.crt,tls.key} "$WORK/"
else
  openssl req -new -x509 -newkey rsa:3072 -nodes -days 730 -sha256 \
    -subj "/CN=$PUBLIC_IP" -addext "subjectAltName=IP:$PUBLIC_IP" \
    -addext 'basicConstraints=critical,CA:FALSE' -addext 'extendedKeyUsage=serverAuth' \
    -addext 'keyUsage=critical,digitalSignature,keyEncipherment' \
    -keyout "$WORK/tls.key" -out "$WORK/tls.crt"
  chgrp "$ACCOUNT" "$WORK/"{tls.crt,tls.key}
  chmod 0640 "$WORK/"{tls.crt,tls.key}
fi
PIN=$(openssl x509 -in "$WORK/tls.crt" -outform DER | openssl dgst -sha256 -r | awk '{print toupper($1)}')
[[ $PIN =~ ^[0-9A-F]{64}$ ]] || fail 'Certificate fingerprint calculation failed.'
printf 'BIND_HOST=0.0.0.0\nPORT=%s\nTCP_RELAY=1\nTLS_CERT_FILE=%s/tls.crt\nTLS_KEY_FILE=%s/tls.key\nSTUN_URL=%s\nSIGNAL_TOKEN=%s\n' \
  "$PORT" "$CFG" "$CFG" "$STUN_URL" "$TOKEN" >"$WORK/server.env"
unset TOKEN
cat >"$WORK/unit" <<EOF
[Unit]
Description=WaterTube Remote Signaling Server
After=network.target

[Service]
Type=simple
User=$ACCOUNT
Group=$ACCOUNT
WorkingDirectory=$APP
EnvironmentFile=$CFG/server.env
ExecStart=$NODE_BIN $APP/server/signaling-server.js
Restart=on-failure
RestartSec=3
UMask=0077
NoNewPrivileges=true
CapabilityBoundingSet=
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
PrivateDevices=true
RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX
ProtectKernelTunables=true
ProtectKernelModules=true
ProtectControlGroups=true
MemoryMax=384M
TasksMax=64

[Install]
WantedBy=multi-user.target
EOF

# First run a real TLS listener on an ephemeral loopback port with a disposable
# token. The final probe uses the same IP SAN and DER pin against the live unit.
probe() {
  run_limited - "$PUBLIC_IP" "$PIN" "$1" "$STUN_URL" <<'NODE'
const [ip, pin, port, stun] = process.argv.slice(2);
const fs = require('node:fs'), tls = require('node:tls'), https = require('node:https');
const crypto = require('node:crypto');
const certFile = './stage/tls.crt', keyFile = './stage/tls.key';
const ca = fs.readFileSync(certFile);
const service = port === '0' ? require('./server/signaling-server.js').createSignalingServer({
  bindHost: '127.0.0.1', port: 0, token: crypto.randomBytes(32).toString('hex'),
  tcpRelay: true, certFile, keyFile, stunUrl: stun, publicDir: false
}) : null;
(async () => {
  const listening = service ? (await service.start()).port : Number(port);
  const data = await new Promise((resolve, reject) => {
    const req = https.get({
      host: '127.0.0.1', port: listening, path: '/api/info', ca, agent: false,
      checkServerIdentity: (_, cert) => tls.checkServerIdentity(ip, cert) ||
        (crypto.createHash('sha256').update(cert.raw).digest('hex').toUpperCase() === pin
          ? undefined : new Error('Certificate mismatch'))
    }, res => {
      let body = '';
      res.on('data', b => { body += b; });
      res.on('error', reject);
      res.on('end', () => resolve(body));
    });
    req.setTimeout(3000, () => req.destroy(new Error('Health check timeout')));
    req.on('error', reject);
  });
  const status = JSON.parse(data);
  if (!status.ok || !status.tokenRequired || !status.tcpRelay ||
      status.version !== require('./package.json').version || !status.transports.includes('rtc-v1')) {
    throw new Error('Unexpected server capabilities');
  }
})().catch(() => { process.exitCode = 1; }).finally(async () => { if (service) await service.stop(); });
NODE
}
probe 0 || fail 'Staged TLS server failed its loopback test. Existing listener untouched.'
check_listener
BACKUP=$(mktemp -d /var/backups/watertube-nat.XXXXXXXX)
if (( OLD )); then cp -p "$UNIT_FILE" "$BACKUP/$UNIT"; fi
if (( PRIOR_CFG )); then cp -p "$CFG/"{server.env,tls.crt,tls.key} "$BACKUP/"; fi
printf 'active=%s\nenabled=%s\n' "$ACTIVE" "$ENABLED" >"$BACKUP/prior-state"
SWITCH=1
if (( ACTIVE )); then systemctl stop "$UNIT"; fi
install -d -m 0750 -o root -g "$ACCOUNT" "$CFG"
touch "$CFG/.watertube-nat"
install -m 0600 "$WORK/server.env" "$CFG/server.env"
install -m 0640 -g "$ACCOUNT" "$WORK/"{tls.crt,tls.key} "$CFG/"
install -m 0644 "$WORK/unit" "$UNIT_FILE"
systemctl daemon-reload
systemctl enable "$UNIT" >/dev/null
systemctl start "$UNIT"
healthy=0
for attempt in {1..10}; do
  if systemctl is-active --quiet "$UNIT" && probe "$PORT"; then healthy=1; break; fi
  sleep 1
done
(( healthy )) || fail 'The new systemd unit failed its TLS health check.'
SWITCH=0
printf 'WSS_URL=wss://%s:%s/ws\nCERT_SHA256=%s\n' "$PUBLIC_IP" "$PUBLIC_PORT" "$PIN"
printf 'TOKEN_FILE=%s/server.env\nBACKUP=%s\n' "$CFG" "$BACKUP"
