#!/usr/bin/env bash
set -euo pipefail

# The local WebRTC controller and standalone Node.js server are separate apps.
ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT_DIR"
mkdir -p dist
STAGE="$(mktemp -d "$ROOT_DIR/dist/.macos-XXXXXX")"
trap 'rm -rf -- "$STAGE"' EXIT
python3 macos/package-client.py
suffix=""
if [[ -n "${WT_CONTROLLER_WSS:-}" ]]; then suffix="-Private"; fi
for arch in arm64 x64; do
  bundle="dist/WaterTube-Remote-macOS-$arch$suffix.zip"
  destination="$STAGE/$arch"
  ditto -x -k "$bundle" "$destination"
  client="$destination/WaterTube Remote.app"
  # Local ad-hoc signing does not provide a Developer ID or notarization.
  codesign --force --deep --sign - "$client"
  codesign --verify --deep --strict "$client"
  ditto -c -k --sequesterRsrc --keepParent "$client" "$STAGE/$arch.zip"
  mv "$STAGE/$arch.zip" "$bundle"
done

mkdir -p "$STAGE/server"
APP="$STAGE/server/WaterTube Server"
node scripts/build-packages.js --stage-server "$APP"
chmod +x "$APP/start.sh"
cat > "$APP/Start.command" <<'EOF'
#!/bin/sh
set -eu
export PATH="/opt/homebrew/bin:/usr/local/bin:$PATH"
cd "$(dirname "$0")"
if ! command -v node >/dev/null 2>&1; then
  echo "WaterTube Server requires Node.js 20 or later."
  exit 1
fi
exec ./start.sh
EOF
chmod +x "$APP/Start.command"
ditto -c -k --sequesterRsrc --keepParent "$APP" dist/WaterTube-Server-macOS.zip
hdiutil create -volname "WaterTube Server" -srcfolder "$STAGE/server" \
  -ov -format UDZO dist/WaterTube-Server-macOS.dmg
