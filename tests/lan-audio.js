'use strict';

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { compile, nativeDir } = require('../scripts/build-native');

if (process.platform !== 'win32') {
  console.log('[lan-audio] Windows audio checks skipped on ' + process.platform);
} else {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'wt-audio-'));
  const source = path.join(nativeDir, 'LanAudio.cs');
  const lib = path.join(dir, 'Audio.dll');
  const exe = path.join(dir, 'AudioChecks.exe');
  const flags = ['/langversion:5', '/warnaserror+'];
  try {
    // Check production declarations without loading the library. The test
    // binary never contains the code that can open an audio endpoint.
    compile(lib, [source], [...flags, '/target:library']);
    compile(exe, [source, path.join(__dirname, 'LanAudioChecks.cs')], [
      ...flags, '/target:exe', '/define:AUDIO_CHECKS', '/main:LanAudioChecks'
    ]);
    execFileSync(exe, [], { windowsHide: true, cwd: dir, timeout: 30000, stdio: 'inherit' });
  } finally {
    for (const file of [lib, exe]) fs.rmSync(file, { force: true });
    fs.rmdirSync(dir);
  }
}
