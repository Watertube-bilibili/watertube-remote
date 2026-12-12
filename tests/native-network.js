'use strict';

// Run after the normal Windows build. All network traffic in this test stays
// on 127.0.0.1. No platform profile, updater, external ICE server or LAN socket.
const assert = require('node:assert/strict');
const { randomBytes, X509Certificate } = require('node:crypto');
const { execFile, execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { promisify } = require('node:util');
const { createSignalingServer } = require('../server/signaling-server');
const { nativeDir, compile } = require('../scripts/build-native');

function buildFixture(dir) {
  const exe = path.join(dir, 'NativeNetwork.exe');
  const excluded = new Set(['SetupInstaller.cs']);
  const sources = fs.readdirSync(nativeDir)
    .filter(file => file.endsWith('.cs') && !excluded.has(file))
    .map(file => path.join(nativeDir, file));
  compile(exe, [...sources, path.join(__dirname, 'NativeNetwork.cs')], [
    '/target:exe', '/main:WaterTubeDesktop.WaterTubeMainForm',
    '/r:System.Security.dll', '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll'
  ]);
  fs.copyFileSync(path.join(nativeDir, 'datachannel.dll'), path.join(dir, 'datachannel.dll'));
  return exe;
}

async function run(dir) {
  const exe = buildFixture(dir);
  const gitSSL = path.join(process.env.ProgramFiles || 'C:/Program Files', 'Git/mingw64/bin/openssl.exe');
  const openssl = fs.existsSync(gitSSL) ? gitSSL : 'openssl';
  const keyFile = path.join(dir, 'key.pem');
  const certFile = path.join(dir, 'certificate.pem');
  execFileSync(openssl, [
    'req', '-new', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=localhost',
    '-addext', 'subjectAltName=IP:127.0.0.1', '-keyout', keyFile, '-out', certFile
  ], { windowsHide: true, stdio: 'pipe' });
  const pin = new X509Certificate(fs.readFileSync(certFile)).fingerprint256.replaceAll(':', '');
  const token = randomBytes(32).toString('hex');
  const service = createSignalingServer({
    port: 0, bindHost: '127.0.0.1', keyFile, certFile, token, publicDir: false,
    tcpRelay: true, allowLegacyFrames: false, turnHost: '', turnSecret: '', stunUrl: ''
  });
  const counts = new Map();
  let secure = true, relayBytes = 0, forcedDrop = false;
  service.wss.on('connection', (ws, req, url) => {
    secure &&= !!req.socket.encrypted && !url.search && req.socket.remoteAddress === '127.0.0.1';
    ws.on('message', (raw, binary) => {
      if (url.pathname === '/relay' && binary) {
        relayBytes += raw.length;
        return;
      }
      const data = JSON.parse(raw);
      const name = data.type === 'signal' ? data.payload.type : data.type;
      counts.set(name, (counts.get(name) || 0) + 1);
      if (name === 'ping' && data.ts === -1234) {
        forcedDrop = true;
        ws.socket.destroy();
      }
    });
  });
  const { port } = await service.start();
  try {
    const result = await promisify(execFile)(exe, [String(port)], {
      windowsHide: true, timeout: 90000, cwd: dir,
      env: { ...process.env, WT_NETWORK_TOKEN: token, WT_NETWORK_PIN: pin }
    });
    process.stdout.write(result.stdout);
    assert.ok(secure && forcedDrop, 'Expected pinned loopback WSS and an intentional disconnect');
    assert.equal(counts.get('auth'), 3, 'Two peers and one reconnect must authenticate');
    assert.equal(counts.get('register-host'), 1);
    assert.equal(counts.get('connect-request'), 3);
    assert.equal(counts.get('tcp-fallback'), 2);
    assert.equal(counts.get('tcp-ready'), 2);
    assert.equal(counts.get('relay-auth'), 4);
    assert.ok(relayBytes > 0, 'Missing relay TLS records');
    for (const name of ['offer', 'native-frame', 'native-input', 'native-meta', 'native-bulk']) {
      assert.ok(!counts.has(name), 'Unexpected traffic while forcing TCP relay: ' + name);
    }
    assert.equal(fs.existsSync(path.join(dir, 'data')), false, 'Preview wrote configuration');
    console.log('[native-network] Two TLS-pinned relay negotiations, no WebRTC offer or unencrypted session messages');
  } catch (error) {
    console.error('[native-network] Packet counts', Object.fromEntries(counts));
    throw error;
  } finally {
    await service.stop();
  }
}

async function main() {
  if (process.platform !== 'win32') {
    console.log('[native-network] Windows integration test skipped on ' + process.platform);
    return;
  }
  const parent = fs.realpathSync(os.tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'wt-network-'));
  try { await run(dir); }
  finally {
    const actual = fs.realpathSync(dir);
    if (path.dirname(actual) === parent && path.basename(actual).startsWith('wt-network-')) {
      fs.rmSync(actual, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

main().catch(error => {
  if (error.stdout) process.stdout.write(error.stdout);
  console.error(error.message);
  process.exitCode = 1;
});
