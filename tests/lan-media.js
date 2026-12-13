'use strict';

// The synthetic build has no desktop, audio device, clipboard or keyboard
// implementation. Both TLS endpoints are restricted to IPv4 loopback.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir } = require('../scripts/build-native');

if (process.platform !== 'win32') {
  console.log('[lan-media] Windows loopback checks skipped on ' + process.platform);
} else {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'wt-media-'));
  const exe = path.join(dir, 'LanMediaChecks.exe');
  try {
    const sources = ['LanFrames', 'LanRuns', 'LanWire', 'LanMedia', 'LanStream']
      .map(name => path.join(nativeDir, name + '.cs'));
    compile(exe, [...sources, path.join(__dirname, 'LanMediaChecks.cs')], [
      '/target:exe', '/langversion:5', '/define:LAN_CHECKS', '/main:LanMediaChecks',
      '/r:System.Security.dll'
    ]);
    execFileSync(exe, [], { cwd: dir, windowsHide: true, timeout: 120000, stdio: 'inherit' });
  } finally {
    fs.rmSync(exe, { force: true });
    fs.rmdirSync(dir);
  }
}
