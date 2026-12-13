'use strict';

// Standalone, opt-in performance run. No native capture or user input module
// is linked. The fixture obtains decoded payload sizes from LAN_CHECKS only.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir } = require('../scripts/build-native');

if (process.platform !== 'win32') {
  console.log('[lan-motion] Windows motion benchmark skipped on ' + process.platform);
} else {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'wt-lan-motion-'));
  const exe = path.join(dir, 'LanMotionBench.exe');
  try {
    const sources = ['LanStream', 'LanWire', 'LanFrames', 'LanRuns', 'LanMedia']
      .map(name => path.join(nativeDir, name + '.cs'));
    compile(exe, [...sources, path.join(__dirname, 'LanMotionBench.cs')], [
      '/target:exe', '/langversion:5', '/define:LAN_CHECKS', '/main:LanMotionBench',
      '/r:System.Security.dll'
    ]);
    execFileSync(exe, [], { cwd: dir, windowsHide: true, timeout: 900000, stdio: 'inherit' });
  } finally {
    fs.rmSync(exe, { force: true });
    fs.rmdirSync(dir);
  }
}
