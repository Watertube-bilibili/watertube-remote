#!/usr/bin/env bash
set -euo pipefail

# Linux distributes the standalone signaling service. It never opens a browser.
ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT_DIR"
VERSION="$(node -p 'require("./package.json").version')"
mkdir -p dist
STAGE="$(mktemp -d "$ROOT_DIR/dist/.linux-XXXXXX")"
trap 'rm -rf -- "$STAGE"' EXIT
APP="$STAGE/watertube-server"
node scripts/build-packages.js --stage-server "$APP"
chmod +x "$APP/start.sh"
tar -czf dist/WaterTube-Server-Linux.tar.gz -C "$STAGE" watertube-server

DEB="$STAGE/deb"
mkdir -p "$DEB/DEBIAN" "$DEB/opt" "$DEB/usr/bin"
cp -R "$APP" "$DEB/opt/"
cat > "$DEB/DEBIAN/control" <<EOF
Package: watertube-server
Version: $VERSION
Section: net
Priority: optional
Architecture: all
Depends: nodejs (>= 20)
Maintainer: WaterTube Remote
Description: WaterTube Remote WebRTC signaling service
EOF
cat > "$DEB/usr/bin/watertube-server" <<'EOF'
#!/bin/sh
exec /opt/watertube-server/start.sh "$@"
EOF
chmod +x "$DEB/usr/bin/watertube-server"
dpkg-deb --build --root-owner-group "$DEB" "dist/watertube-server_${VERSION}_all.deb"
