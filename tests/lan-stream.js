'use strict';

// Neither the normal app nor its desktop capture implementation is linked into
// the TLS fixture. The two resource checks each run in their own process.
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir, root } = require('../scripts/build-native');

function run(dir) {
  const options = { cwd: dir, windowsHide: true, timeout: 720000, stdio: 'inherit' };
  function check(name, files, flags = []) {
    const exe = path.join(dir, name + '.exe');
    const sources = files.map(file => path.join(nativeDir, file + '.cs'));
    compile(exe, [...sources, path.join(__dirname, name + '.cs')], [
      '/target:exe', '/langversion:5', '/main:' + name, ...flags
    ]);
    execFileSync(exe, [], options);
  }
  check('LanStreamChecks', ['LanFrames', 'LanStream', 'LanWire', 'LanRuns', 'LanMedia'], [
    '/define:LAN_CHECKS', '/r:System.Security.dll'
  ]);
  check('LanVirtualPadChecks', ['LanVirtualPad'], ['/main:WaterTubeDesktop.LanVirtualPadChecks']);
  check('LanCaptureChecks', ['LanCapture']);
  const payload = path.join(dir, 'Payload.zip');
  const files = ['HarmonyOS_Sans_SC_Regular.ttf', 'HarmonyOS_Sans_SC_Bold.ttf', 'LICENSE.txt'];
  execFileSync('tar.exe', ['-a', '-cf', payload, '-C', path.join(root, 'public'),
    ...files.map(name => 'fonts/' + name)], options);
  check('FontChecks', ['AppFonts', 'Ink', 'PopupMenu', 'SetupInstaller'], [
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:Microsoft.CSharp.dll',
    '/resource:' + payload + ',Payload.zip'
  ]);
}

function main() {
  if (process.platform !== 'win32') {
    console.log('[lan-stream] Windows integration checks skipped on ' + process.platform);
    return;
  }
  const base = path.join(root, 'dist', 'qa-1.4-capture');
  fs.mkdirSync(base, { recursive: true });
  const parent = fs.realpathSync(base);
  const dir = fs.mkdtempSync(path.join(parent, 'lan-checks-'));
  process.env.TMP = process.env.TEMP = dir;
  try { run(dir); }
  finally {
    const actual = fs.realpathSync(dir);
    if (path.dirname(actual) === parent && path.basename(actual).startsWith('lan-checks-')) {
      fs.rmSync(actual, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

main();
