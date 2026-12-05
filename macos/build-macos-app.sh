#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST_DIR="${ROOT_DIR}/dist"
APP_NAME="WaterTube Remote"
APP_BUNDLE="${DIST_DIR}/${APP_NAME}.app"

mkdir -p "${DIST_DIR}" "${ROOT_DIR}/native"
echo "[macos] Compiling WaterTubeHostMac.swift..."
swiftc -O "${ROOT_DIR}/macos/WaterTubeHostMac.swift" -o "${ROOT_DIR}/native/WaterTubeHostMac"
chmod +x "${ROOT_DIR}/native/WaterTubeHostMac"

rm -rf "${APP_BUNDLE}"
mkdir -p "${APP_BUNDLE}/Contents/MacOS" "${APP_BUNDLE}/Contents/Resources/app/native"

cat >"${APP_BUNDLE}/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>WaterTube Remote</string>
  <key>CFBundleDisplayName</key>
  <string>WaterTube Remote</string>
  <key>CFBundleIdentifier</key>
  <string>com.watertube.remote</string>
  <key>CFBundleVersion</key>
  <string>1.0.0</string>
  <key>CFBundleShortVersionString</key>
  <string>1.0.0</string>
  <key>CFBundleExecutable</key>
  <string>WaterTubeRemote</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>LSMinimumSystemVersion</key>
  <string>12.0</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
EOF

cat >"${APP_BUNDLE}/Contents/MacOS/WaterTubeRemote" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
CONTENTS_DIR="$(cd "$(dirname "$0")/.." && pwd)"
APP_DIR="${CONTENTS_DIR}/Resources/app"
export PATH="/opt/homebrew/bin:/usr/local/bin:${PATH}"

if ! command -v node >/dev/null 2>&1; then
  osascript -e 'display dialog "WaterTube Remote requires Node.js >= 20. Install via https://nodejs.org or brew install node." buttons {"OK"} default button "OK"'
  exit 1
fi

PORT="${PORT:-8787}"
cd "${APP_DIR}"
node server/signaling-server.js >/tmp/watertube-remote.log 2>&1 &
SRV_PID=$!
trap 'kill $SRV_PID 2>/dev/null || true' EXIT
sleep 1

URL="http://127.0.0.1:${PORT}/?mode=desktop"
if [[ -d "/Applications/Google Chrome.app" ]]; then
  open -W -n -a "Google Chrome" --args "--app=${URL}" "--window-size=1260,820"
elif [[ -d "/Applications/Microsoft Edge.app" ]]; then
  open -W -n -a "Microsoft Edge" --args "--app=${URL}" "--window-size=1260,820"
else
  open "${URL}"
  wait $SRV_PID
fi
EOF
chmod +x "${APP_BUNDLE}/Contents/MacOS/WaterTubeRemote"

cp -R "${ROOT_DIR}/server" "${ROOT_DIR}/public" "${ROOT_DIR}/package.json" "${ROOT_DIR}/icon.svg" "${ROOT_DIR}/README.md" "${APP_BUNDLE}/Contents/Resources/app/"
cp "${ROOT_DIR}/icon.svg" "${APP_BUNDLE}/Contents/Resources/app/public/icon.svg"
cp "${ROOT_DIR}/native/WaterTubeHostMac" "${APP_BUNDLE}/Contents/Resources/app/native/WaterTubeHostMac"

echo "[macos] Packaging WaterTube-Remote-macOS.zip..."
(cd "${DIST_DIR}" && rm -f WaterTube-Remote-macOS.zip && ditto -c -k --sequesterRsrc --keepParent "${APP_NAME}.app" WaterTube-Remote-macOS.zip)

echo "[macos] Packaging WaterTube-Remote-macOS.dmg..."
DMG_STAGE="${DIST_DIR}/_dmg_stage"
rm -rf "${DMG_STAGE}"
mkdir -p "${DMG_STAGE}"
cp -R "${APP_BUNDLE}" "${DMG_STAGE}/"
ln -s /Applications "${DMG_STAGE}/Applications"
rm -f "${DIST_DIR}/WaterTube-Remote-macOS.dmg"
hdiutil create -volname "WaterTube Remote" -srcfolder "${DMG_STAGE}" -ov -format UDZO "${DIST_DIR}/WaterTube-Remote-macOS.dmg"
rm -rf "${DMG_STAGE}"

ls -lh "${DIST_DIR}/WaterTube-Remote-macOS.dmg" "${DIST_DIR}/WaterTube-Remote-macOS.zip"
