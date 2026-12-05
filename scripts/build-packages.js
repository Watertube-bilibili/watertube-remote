const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const root = path.resolve(__dirname, '..');
const appVersion = JSON.parse(fs.readFileSync(path.join(root, 'package.json'), 'utf8')).version || '1.1.0';
const distDir = path.join(root, 'dist');
const nativeDir = path.join(root, 'native');

// 1. Ensure native binaries & icon.ico are built
execFileSync(process.execPath, [path.join(__dirname, 'build-native.js')], { stdio: 'inherit' });

const cscPaths = [
  'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe',
  'C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe'
];
const csc = cscPaths.find((p) => fs.existsSync(p));
if (!csc) throw new Error('csc.exe not found');

fs.mkdirSync(distDir, { recursive: true });
const stageWin = path.join(distDir, '_stage_win');
const stageWin7 = path.join(distDir, '_stage_win7');
const stageSrv = path.join(distDir, '_stage_srv');
const stageMac = path.join(distDir, '_stage_mac');
const stageLin = path.join(distDir, '_stage_lin');

for (const d of [stageWin, stageWin7, stageSrv, stageMac, stageLin]) {
  fs.rmSync(d, { recursive: true, force: true });
  fs.mkdirSync(d, { recursive: true });
}

function copyRec(srcRel, destRoot) {
  const src = path.join(root, srcRel);
  const dst = path.join(destRoot, srcRel);
  if (!fs.existsSync(src)) return;
  const st = fs.statSync(src);
  if (st.isDirectory()) {
    fs.mkdirSync(dst, { recursive: true });
    for (const item of fs.readdirSync(src)) {
      copyRec(path.join(srcRel, item), destRoot);
    }
  } else {
    fs.mkdirSync(path.dirname(dst), { recursive: true });
    fs.copyFileSync(src, dst);
  }
}

function zipFolder(srcDir, outZip) {
  if (fs.existsSync(outZip)) fs.unlinkSync(outZip);
  const ps = `Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory('${srcDir.replace(/'/g, "''")}', '${outZip.replace(/'/g, "''")}', [System.IO.Compression.CompressionLevel]::Optimal, $false)`;
  execFileSync('powershell.exe', ['-NoProfile', '-Command', ps], { stdio: 'inherit' });
}

// 2. Compile pure native WaterTubeDesktop.cs (zero WebView / zero 127.0.0.1 / zero Node.js)
const icoPath = path.join(root, 'assets', 'icon.ico');
const desktopSrc = path.join(nativeDir, 'WaterTubeDesktop.cs');
function compileDesktop(outExe, platform) {
  execFileSync(
    csc,
    [
      '/nologo',
      '/optimize+',
      `/platform:${platform}`,
      '/target:winexe',
      `/win32icon:${icoPath}`,
      '/r:System.dll',
      '/r:System.Core.dll',
      '/r:System.Drawing.dll',
      '/r:System.Windows.Forms.dll',
      '/r:System.Web.Extensions.dll',
      `/out:${outExe}`,
      desktopSrc
    ],
    { stdio: 'inherit' }
  );
}
compileDesktop(path.join(stageWin, 'WaterTubeRemote.exe'), 'x64');
compileDesktop(path.join(stageWin7, 'WaterTubeRemote.exe'), 'anycpu');

// 3. Win64 & Win7 Pure Native Portable + Standalone Signaling Server
for (const item of ['assets', 'icon.svg', 'README.md']) {
  copyRec(item, stageWin);
  copyRec(item, stageWin7);
}

for (const item of ['server', 'public', 'deploy', 'package.json', 'icon.svg', 'README.md']) {
  copyRec(item, stageSrv);
}

const winZip = path.join(distDir, 'WaterTube-Remote-Win64-Portable.zip');
const win7Zip = path.join(distDir, 'WaterTube-Remote-Win7-Portable.zip');
const srvZip = path.join(distDir, 'WaterTube-Server-Standalone.zip');
zipFolder(stageWin, winZip);
zipFolder(stageWin7, win7Zip);
zipFolder(stageSrv, srvZip);

// 4. macOS Portable App Bundle (.app inside zip; auto-compiles swift helper on first launch)
const macApp = path.join(stageMac, 'WaterTube Remote.app');
const macAppRes = path.join(macApp, 'Contents', 'Resources', 'app');
fs.mkdirSync(path.join(macApp, 'Contents', 'MacOS'), { recursive: true });
fs.mkdirSync(macAppRes, { recursive: true });
fs.writeFileSync(
  path.join(macApp, 'Contents', 'Info.plist'),
  `<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>WaterTube Remote</string>
  <key>CFBundleDisplayName</key><string>WaterTube Remote</string>
  <key>CFBundleIdentifier</key><string>com.watertube.remote</string>
  <key>CFBundleVersion</key><string>${appVersion}</string>
  <key>CFBundleShortVersionString</key><string>${appVersion}</string>
  <key>CFBundleExecutable</key><string>WaterTubeRemote</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>\n`
);
fs.writeFileSync(
  path.join(macApp, 'Contents', 'MacOS', 'WaterTubeRemote'),
  `#!/usr/bin/env bash
set -euo pipefail
CONTENTS_DIR="$(cd "$(dirname "$0")/.." && pwd)"
APP_DIR="\${CONTENTS_DIR}/Resources/app"
export PATH="/opt/homebrew/bin:/usr/local/bin:\${PATH}"
if ! command -v node >/dev/null 2>&1; then
  osascript -e 'display dialog "WaterTube Remote requires Node.js >= 20 (brew install node)." buttons {"OK"}'
  exit 1
fi
mkdir -p "\${APP_DIR}/native"
if [[ ! -x "\${APP_DIR}/native/WaterTubeHostMac" ]] && command -v swiftc >/dev/null 2>&1; then
  swiftc -O "\${APP_DIR}/macos/WaterTubeHostMac.swift" -o "\${APP_DIR}/native/WaterTubeHostMac" || true
fi
PORT="\${PORT:-8787}"
cd "\${APP_DIR}"
node server/signaling-server.js >/tmp/watertube-remote.log 2>&1 &
SRV_PID=$!
trap 'kill $SRV_PID 2>/dev/null || true' EXIT
sleep 1
URL="http://127.0.0.1:\${PORT}/?mode=desktop"
if [[ -d "/Applications/Google Chrome.app" ]]; then
  open -W -n -a "Google Chrome" --args "--app=\${URL}" "--window-size=1260,820"
elif [[ -d "/Applications/Microsoft Edge.app" ]]; then
  open -W -n -a "Microsoft Edge" --args "--app=\${URL}" "--window-size=1260,820"
else
  open "\${URL}"
  wait $SRV_PID
fi\n`
);
for (const item of ['server', 'public', 'macos', 'package.json', 'icon.svg', 'README.md']) {
  copyRec(item, macAppRes);
}
const macZip = path.join(distDir, 'WaterTube-Remote-macOS-Portable.zip');
zipFolder(stageMac, macZip);

// 5. Linux Portable Zip
const linRoot = path.join(stageLin, 'watertube-remote');
fs.mkdirSync(linRoot, { recursive: true });
for (const item of ['server', 'public', 'deploy', 'package.json', 'icon.svg', 'README.md']) {
  copyRec(item, linRoot);
}
fs.writeFileSync(
  path.join(linRoot, 'start.sh'),
  `#!/usr/bin/env bash
set -euo pipefail
DIR="$(cd "$(dirname "$0")" && pwd)"
PORT="\${PORT:-8787}"
cd "$DIR"
node server/signaling-server.js &
SRV_PID=$!
trap 'kill $SRV_PID 2>/dev/null || true' EXIT
sleep 1
if command -v xdg-open >/dev/null 2>&1; then
  xdg-open "http://127.0.0.1:\${PORT}/?mode=desktop" >/dev/null 2>&1 || true
fi
wait $SRV_PID\n`
);
const linZip = path.join(distDir, 'WaterTube-Remote-Linux-Portable.zip');
zipFolder(stageLin, linZip);

// 6. Compile SetupInstaller.exe embedding Portable.zip (Win64 + Win7 SP1+)
const setupExe = path.join(distDir, 'WaterTube-Remote-Win64-Setup.exe');
const setupWin7Exe = path.join(distDir, 'WaterTube-Remote-Win7-Setup.exe');
function compileSetup(outExe, payloadZip, platform) {
  execFileSync(
    csc,
    [
      '/nologo',
      '/optimize+',
      `/platform:${platform}`,
      '/target:winexe',
      `/win32icon:${icoPath}`,
      '/r:System.dll',
      '/r:System.Drawing.dll',
      '/r:System.Windows.Forms.dll',
      '/r:System.IO.Compression.dll',
      '/r:System.IO.Compression.FileSystem.dll',
      '/r:Microsoft.CSharp.dll',
      `/resource:${payloadZip},Payload.zip`,
      `/out:${outExe}`,
      path.join(nativeDir, 'SetupInstaller.cs')
    ],
    { stdio: 'inherit' }
  );
}
compileSetup(setupExe, winZip, 'x64');
compileSetup(setupWin7Exe, win7Zip, 'anycpu');

for (const d of [stageWin, stageWin7, stageSrv, stageMac, stageLin]) {
  fs.rmSync(d, { recursive: true, force: true });
}

for (const f of [setupExe, setupWin7Exe, winZip, win7Zip, macZip, linZip, srvZip]) {
  const s = fs.statSync(f);
  console.log(`[pack] ${path.basename(f)}: ${(s.size / 1024).toFixed(1)} KB`);
}
