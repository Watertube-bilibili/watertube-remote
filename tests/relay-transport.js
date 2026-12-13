'use strict';
const assert = require('node:assert/strict');
const { randomBytes, X509Certificate } = require('node:crypto');
const { execFile, execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { promisify } = require('node:util');
const { createSignalingServer } = require('../server/signaling-server');
const { nativeDir, compile } = require('../scripts/build-native');

async function main() {
  if (process.platform !== 'win32') {
    console.log('[relay] Skipping Windows native TLS test on ' + process.platform);
    return;
  }
  const parent = fs.realpathSync(os.tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'wt-relay-'));
  const token = randomBytes(32).toString('hex');
  let service;
  try {
    const git = path.join(process.env.ProgramFiles || 'C:/Program Files', 'Git/mingw64/bin/openssl.exe');
    const openssl = fs.existsSync(git) ? git : 'openssl';
    let certFile = '', keyFile = '', pin = '';
    const probe = require('node:child_process').spawnSync(openssl, ['version'], { windowsHide: true });
    if (!probe.error && probe.status === 0) {
      certFile = path.join(dir, 'cert.pem');
      keyFile = path.join(dir, 'key.pem');
      execFileSync(openssl, [
        'req', '-new', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=localhost',
        '-addext', 'subjectAltName=IP:127.0.0.1', '-keyout', keyFile, '-out', certFile
      ], { windowsHide: true, stdio: 'pipe' });
      pin = new X509Certificate(fs.readFileSync(certFile)).fingerprint256.replaceAll(':', '');
    }
    service = createSignalingServer({
      bindHost: '127.0.0.1', port: 0, publicDir: false, token, tcpRelay: true,
      turnHost: '', turnSecret: '', stunUrl: '', certFile, keyFile
    });
    const exe = path.join(dir, 'RelaySmoke.exe');
    const sources = ['DesktopCapture.cs', 'AppFonts.cs', 'IncomingFiles.cs', 'DesktopConfig.cs', 'PeerTransport.cs', 'RelayTransport.cs', 'SignalSocket.cs'];
    compile(exe, [...sources.map(file => path.join(nativeDir, file)), path.join(__dirname, 'RelaySmoke.cs')], [
      '/target:exe', '/main:RelaySmoke', '/r:System.Security.dll', '/r:System.Web.Extensions.dll'
    ]);
    let bytes = 0;
    service.wss.on('connection', (ws, req, url) => ws.on('message', (chunk, binary) => {
      if (url.pathname === '/relay' && binary) bytes += chunk.length;
      assert.ok(!chunk.includes('watertube-opaque-'), 'Exposed inner TLS plaintext');
    }));
    const { port } = await service.start();
    const result = await promisify(execFile)(exe, [String(port)], {
      cwd: dir, env: { ...process.env, WT_TEST_TOKEN: token, WT_TEST_PIN: pin }, timeout: 50000, windowsHide: true
    });
    assert.ok(bytes > 450000, 'Expected TLS records over the binary relay');
    process.stdout.write(result.stdout);
    console.log('[relay] Outer transport: ' + (pin ? 'pinned WSS' : 'local WS (no OpenSSL)'));
  } finally {
    if (service) await service.stop();
    if (path.dirname(fs.realpathSync(dir)) === parent && path.basename(dir).startsWith('wt-relay-')) {
      fs.rmSync(dir, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

main().catch(error => {
  if (error.stdout) process.stdout.write(error.stdout);
  console.error(error.message);
  process.exitCode = 1;
});
