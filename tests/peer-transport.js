const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { stagePeerRuntime } = require('../scripts/peer-runtime');

if (process.platform !== 'win32') {
  console.log('[peer] Skipping Windows x64 native transport test on ' + process.platform);
  process.exit(0);
}

const parent = path.resolve(os.tmpdir());
const dir = fs.mkdtempSync(path.join(parent, 'wt-peer-'));
try {
  stagePeerRuntime(dir);
  const exe = path.join(dir, 'PeerSmoke.exe');
  const csc = path.join(process.env.SystemRoot, 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe');
  execFileSync(csc, [
    '/nologo', '/target:exe', '/codepage:65001', '/platform:x64', '/optimize+', '/r:System.Web.Extensions.dll', '/out:' + exe,
    path.resolve(__dirname, '../native/PeerTransport.cs'), path.join(__dirname, 'PeerSmoke.cs')
  ], { cwd: dir, stdio: 'inherit', windowsHide: true });
  execFileSync(exe, [], { cwd: dir, stdio: 'inherit', timeout: 75000, windowsHide: true });
} finally {
  if (path.dirname(dir) === parent && path.basename(dir).startsWith('wt-peer-')) {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 3 });
  }
}
