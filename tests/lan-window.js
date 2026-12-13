'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir, root } = require('../scripts/build-native');

function run(dir) {
  // The only transport linked here is the LAN_CHECKS loopback implementation.
  // Neither desktop capture module nor the main application's entry point is included.
  const modules = ['AppFonts', 'Ink', 'WorkbenchControls', 'PopupMenu', 'SheetDialog', 'LanChoices', 'LanFrames', 'LanWire',
    'LanStream', 'LanRuns', 'LanMedia', 'LanGameInput', 'LanPadReader', 'LanStreamWindow'];
  const sources = modules.map(name => path.join(nativeDir, name + '.cs'));
  const exe = path.join(dir, 'LanWindowChecks.exe');
  const fonts = path.join(dir, 'fonts');
  fs.mkdirSync(fonts);
  for (const name of ['HarmonyOS_Sans_SC_Regular.ttf', 'HarmonyOS_Sans_SC_Bold.ttf', 'LICENSE.txt']) {
    fs.copyFileSync(path.join(root, 'public', 'fonts', name), path.join(fonts, name));
  }
  process.env.TMP = process.env.TEMP = dir;
  compile(exe, [...sources, path.join(__dirname, 'LanWindowChecks.cs')], [
    '/target:exe', '/langversion:5', '/define:LAN_CHECKS', '/main:LanWindowChecks', '/r:System.Security.dll'
  ]);
  const env = { ...process.env, LOCALAPPDATA: path.join(dir, 'Local'), APPDATA: path.join(dir, 'Roaming') };
  fs.mkdirSync(env.LOCALAPPDATA);
  fs.mkdirSync(env.APPDATA);
  execFileSync(exe, [], { cwd: dir, windowsHide: true, timeout: 100000, stdio: 'inherit', env });
}

if (process.platform !== 'win32') {
  console.log('[lan-window] Windows UI checks skipped on ' + process.platform);
} else {
  const base = path.join(root, 'dist', 'qa-1.4-ui');
  fs.mkdirSync(base, { recursive: true });
  const parent = fs.realpathSync(base);
  const dir = fs.mkdtempSync(path.join(parent, 'lan-window-'));
  try { run(dir); }
  finally {
    const resolved = fs.realpathSync(dir);
    if (resolved === dir && path.dirname(resolved) === parent && path.basename(resolved).startsWith('lan-window-')) {
      fs.rmSync(resolved, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}
