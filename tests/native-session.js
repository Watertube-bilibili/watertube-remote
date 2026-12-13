'use strict';

// Unlike the transport-only test, SDP and ICE must pass through the real server
// and both desktop WebSocket clients. The separate LAN test uses hidden forms.
const assert = require('node:assert/strict');
const { randomBytes } = require('node:crypto');
const { execFile } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { promisify } = require('node:util');
const { createSignalingServer } = require('../server/signaling-server');
const { nativeDir, compile } = require('../scripts/build-native');
const { stagePeerRuntime } = require('../scripts/peer-runtime');

async function exercise(dir) {
  const exe = path.join(dir, 'NativeSession.exe');
  const sources = ['DesktopCapture.cs', 'AppFonts.cs', 'IncomingFiles.cs', 'DesktopConfig.cs', 'PeerTransport.cs', 'SignalSocket.cs'];
  compile(exe, [...sources.map(file => path.join(nativeDir, file)), path.join(__dirname, 'NativeSession.cs')], [
    '/target:exe', '/main:NativeSession', '/r:System.Security.dll', '/r:System.Web.Extensions.dll'
  ]);

  const features = path.join(dir, 'NativeFeatures.exe');
  compile(features, [...sources.map(file => path.join(nativeDir, file)), path.join(__dirname, 'NativeFeatures.cs')], [
    '/target:exe', '/main:NativeFeatures', '/r:System.Security.dll', '/r:System.Web.Extensions.dll'
  ]);
  const result = await promisify(execFile)(features, [], { cwd: dir, windowsHide: true, timeout: 10000 });
  process.stdout.write(result.stdout);
  const token = randomBytes(32).toString('hex');
  const service = createSignalingServer({
    bindHost: '127.0.0.1', port: 0, token, publicDir: false,
    allowLegacyFrames: false, stunUrl: '', turnHost: '', turnSecret: '', certFile: '', keyFile: ''
  });
  const bytesByType = new Map();
  service.wss.on('connection', ws => ws.on('message', raw => {
    const packet = JSON.parse(String(raw));
    const type = packet.type === 'signal' ? packet.payload.type : packet.type;
    bytesByType.set(type, (bytesByType.get(type) || 0) + Buffer.byteLength(raw));
  }));
  const { port } = await service.start();
  try {
    const result = await promisify(execFile)(exe, [String(port)], {
      cwd: dir, env: { ...process.env, WT_TEST_TOKEN: token }, windowsHide: true, timeout: 45000
    });
    process.stdout.write(result.stdout);
    for (const type of ['offer', 'answer', 'candidate', 'end-session']) {
      assert.ok(bytesByType.has(type), 'Missing signaling packet: ' + type);
    }
    for (const type of ['native-frame', 'native-input', 'native-meta', 'native-bulk']) {
      assert.ok(!bytesByType.has(type), 'Data leaked through the signaling server: ' + type);
    }
  } finally {
    await service.stop();
  }
}

async function exerciseConsent(dir) {
  const exe = path.join(dir, 'NativeConsent.exe');
  const excluded = new Set(['SetupInstaller.cs']);
  const sources = fs.readdirSync(nativeDir)
    .filter(file => file.endsWith('.cs') && !excluded.has(file))
    .map(file => path.join(nativeDir, file));
  compile(exe, [...sources, path.join(__dirname, 'NativeConsent.cs'), path.join(__dirname, 'NativeUi.cs'), path.join(__dirname, 'NativeTray.cs'),
    path.join(__dirname, 'NativeViewer.cs'), path.join(__dirname, 'NativeUploads.cs'), path.join(__dirname, 'NativeRequests.cs')], [
    '/target:exe', '/main:WaterTubeDesktop.WaterTubeMainForm', '/define:TEST_CAPTURE',
    '/r:System.Security.dll', '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll'
  ]);
  const result = await promisify(execFile)(exe, [], {
    cwd: dir, windowsHide: true, timeout: 85000
  });
  process.stdout.write(result.stdout);
  assert.equal(fs.existsSync(path.join(dir, 'data')), false, 'Preview mode wrote app settings');
}

async function main() {
  if (process.platform !== 'win32') {
    console.log('[native-session] Skipping Windows x64 integration test on ' + process.platform);
    return;
  }
  const parent = fs.realpathSync(os.tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'wt-session-'));
  try {
    stagePeerRuntime(dir);
    if (!process.argv.includes('--consent-only')) await exercise(dir);
    await exerciseConsent(dir);
  } finally {
    const resolved = fs.realpathSync(dir);
    if (path.dirname(resolved) === parent && path.basename(resolved).startsWith('wt-session-')) {
      fs.rmSync(resolved, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

main().catch(error => {
  if (error.stdout) process.stdout.write(error.stdout);
  console.error(error.message);
  process.exitCode = 1;
});
