#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST_DIR="${ROOT_DIR}/dist"
STAGE="${DIST_DIR}/_linux_tar"
DEB_STAGE="${DIST_DIR}/_linux_deb"

rm -rf "${STAGE}" "${DEB_STAGE}"
mkdir -p "${STAGE}/watertube-remote/public" "${DIST_DIR}"

cp -R "${ROOT_DIR}/server" "${ROOT_DIR}/public" "${ROOT_DIR}/deploy" "${ROOT_DIR}/package.json" "${ROOT_DIR}/icon.svg" "${ROOT_DIR}/README.md" "${STAGE}/watertube-remote/"
cp "${ROOT_DIR}/icon.svg" "${STAGE}/watertube-remote/public/icon.svg"

cat >"${STAGE}/watertube-remote/start.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
DIR="$(cd "$(dirname "$0")" && pwd)"
PORT="${PORT:-8787}"
cd "$DIR"
node server/signaling-server.js &
SRV_PID=$!
trap 'kill $SRV_PID 2>/dev/null || true' EXIT
sleep 1
if command -v xdg-open >/dev/null 2>&1; then
  xdg-open "http://127.0.0.1:${PORT}/?mode=desktop" >/dev/null 2>&1 || true
fi
wait $SRV_PID
EOF
chmod +x "${STAGE}/watertube-remote/start.sh"

tar -czf "${DIST_DIR}/WaterTube-Remote-Linux-x64.tar.gz" -C "${STAGE}" watertube-remote

# Build .deb package
mkdir -p "${DEB_STAGE}/DEBIAN" "${DEB_STAGE}/opt/watertube-remote" "${DEB_STAGE}/usr/local/bin" "${DEB_STAGE}/usr/share/applications"
cp -R "${STAGE}/watertube-remote/"* "${DEB_STAGE}/opt/watertube-remote/"

cat >"${DEB_STAGE}/DEBIAN/control" <<'EOF'
Package: watertube-remote
Version: 1.0.0
Section: net
Priority: optional
Architecture: all
Depends: nodejs (>= 20)
Maintainer: WaterTube Remote
Description: Ultra-compact WebRTC P2P remote PC controller with iOS 27 Liquid Glass UI
EOF

cat >"${DEB_STAGE}/usr/local/bin/watertube-remote" <<'EOF'
#!/usr/bin/env bash
exec /opt/watertube-remote/start.sh "$@"
EOF
chmod +x "${DEB_STAGE}/usr/local/bin/watertube-remote"

cat >"${DEB_STAGE}/usr/share/applications/watertube-remote.desktop" <<'EOF'
[Desktop Entry]
Name=WaterTube Remote
Comment=WebRTC P2P Remote Control
Exec=/usr/local/bin/watertube-remote
Terminal=false
Type=Application
Categories=Network;RemoteAccess;
EOF

dpkg-deb --build "${DEB_STAGE}" "${DIST_DIR}/watertube-remote_1.0.0_all.deb"

rm -rf "${STAGE}" "${DEB_STAGE}"
ls -lh "${DIST_DIR}/WaterTube-Remote-Linux-x64.tar.gz" "${DIST_DIR}/watertube-remote_1.0.0_all.deb"
