const fs = require('fs');
const path = require('path');
const { spawn, execFileSync } = require('child_process');
const { createSignalingServer } = require('../server/signaling-server');

const root = path.resolve(__dirname, '..');
const exePath = path.join(root, 'native', 'WaterTubeHost.exe');
if (!fs.existsSync(exePath)) {
  execFileSync(process.execPath, [path.join(__dirname, 'build-native.js')], { stdio: 'inherit' });
}

function findBrowser() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe'
  ];
  return candidates.find((p) => fs.existsSync(p)) || null;
}

(async () => {
  const basePort = Number(process.env.PORT || 8787);
  const srv = createSignalingServer({
    port: basePort,
    token: process.env.SIGNAL_TOKEN || '',
    publicDir: path.join(root, 'public')
  });

  const info = await srv.start(true);
  const appUrl = `http://127.0.0.1:${info.port}/?mode=desktop`;
  console.log(`[WaterTube Remote] Local server listening on ${appUrl}`);
  if (info.lanUrls.length > 0) {
    console.log(`[WaterTube Remote] Mobile/LAN Web Controller: ${info.lanUrls[0]}`);
  }

  const browser = findBrowser();
  if (!browser) {
    console.log('[WaterTube Remote] Edge/Chrome not found; open this URL in any browser:', appUrl);
    return;
  }

  const profileDir = path.join(root, '.impeccable', 'app-profile');
  fs.mkdirSync(profileDir, { recursive: true });

  const startAt = Date.now();
  const child = spawn(
    browser,
    [
      `--app=${appUrl}`,
      `--user-data-dir=${profileDir}`,
      '--window-size=1260,820',
      '--no-first-run',
      '--no-default-browser-check'
    ],
    { stdio: 'ignore', detached: false }
  );

  child.on('exit', async () => {
    // If Edge handed off the window to an existing browser process quickly (< 5s), keep the local server alive!
    if (Date.now() - startAt < 5000) {
      console.log('[WaterTube Remote] App window opened in existing browser session; keeping local server alive (Ctrl+C to stop).');
      return;
    }
    await srv.stop();
    process.exit(0);
  });

  const shutdown = async () => {
    try { child.kill(); } catch {}
    await srv.stop();
    process.exit(0);
  };
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
})();
