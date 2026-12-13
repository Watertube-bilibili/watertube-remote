'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir, root } = require('../scripts/build-native');

if (process.platform !== 'win32') {
  console.log('[lan-input] Windows checks skipped on ' + process.platform);
} else {
  const base = path.join(root, 'dist', 'qa-1.5-input');
  fs.mkdirSync(base, { recursive: true });
  const parent = fs.realpathSync(base);
  const dir = fs.mkdtempSync(path.join(parent, 'checks-'));
  try {
    const source = path.join(nativeDir, 'LanGameInput.cs');
    const fixture = path.join(dir, 'LanGameInputChecks.exe');
    process.env.TMP = process.env.TEMP = dir;
    // The production build is compile-only. The standalone fixture excludes
    // the native dispatch entry point entirely and uses a memory sink.
    compile(path.join(dir, 'GameInput.dll'), [source],
      ['/target:library', '/langversion:5', '/warnaserror+']);
    compile(fixture, [source, path.join(__dirname, 'LanGameInputChecks.cs')],
      ['/target:exe', '/langversion:5', '/warnaserror+', '/define:LAN_CHECKS']);
    execFileSync(fixture, [], { cwd: dir, windowsHide: true, timeout: 30000, stdio: 'inherit' });
  } finally {
    const actual = fs.realpathSync(dir);
    if (path.dirname(actual) === parent && path.basename(actual).startsWith('checks-')) {
      fs.rmSync(actual, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}
