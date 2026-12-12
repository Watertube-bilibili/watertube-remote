'use strict';

// Optional Windows integration test. Set NODE_PATH to a development installation
// of @roamhq/wrtc@0.10.0. The only signaling path is the WT1 exchange over pipes.
const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const { randomBytes } = require('node:crypto');
const { once } = require('node:events');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');
const { setTimeout: delay } = require('node:timers/promises');
const { compile, nativeDir } = require('../scripts/build-native');
const { stagePeerRuntime } = require('../scripts/peer-runtime');

if (process.platform !== 'win32') {
  console.log('[manual-interop] Requires Windows x64');
  process.exit(0);
}
try { require.resolve('@roamhq/wrtc'); }
catch {
  console.log('[manual-interop] Skipped. Install @roamhq/wrtc in a development-only folder and set NODE_PATH.');
  process.exit(0);
}
globalThis.RTCPeerConnection = require('@roamhq/wrtc').RTCPeerConnection;
require('../public/js/native-peer');

function encode(id, signals) {
  return 'WT1.' + Buffer.from(JSON.stringify({ id, signals }), 'utf8').toString('base64');
}

function decode(code, id) {
  assert.ok(code.startsWith('WT1.') && code.length < 180000, 'Invalid WT1 answer');
  const reply = JSON.parse(Buffer.from(code.slice(4), 'base64').toString('utf8'));
  assert.equal(reply.id, id);
  assert.equal(reply.signals.filter(s => s.type === 'answer').length, 1);
  assert.ok(reply.signals.some(s => s.type === 'candidate'));
  for (const packet of reply.signals) {
    assert.ok(!('pin' in packet) && !('passcode' in packet), 'Unexpected PIN in WT1');
    if (packet.type === 'answer') assert.ok(packet.sdp.startsWith('v=0') && packet.sdp.includes('a=fingerprint:'));
    else assert.ok(packet.type === 'candidate' && /^(?:a=)?candidate:/.test(packet.candidate) && typeof packet.mid === 'string');
  }
  return reply.signals;
}

async function exercise(dir) {
  const exe = path.join(dir, 'ManualInterop.exe');
  const excluded = new Set(['SetupInstaller.cs']);
  const app = fs.readdirSync(nativeDir).filter(f => f.endsWith('.cs') && !excluded.has(f));
  compile(exe, [...app.map(f => path.join(nativeDir, f)), path.join(__dirname, 'ManualInterop.cs')], [
    '/target:exe', '/main:WaterTubeDesktop.WaterTubeMainForm',
    '/r:System.Security.dll', '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll'
  ]);
  const id = 'web-' + randomBytes(16).toString('hex');
  const signals = [];
  let proc, exited, timeout, error;
  let rejected = false, pending = false, declined = false, waiting = false;
  const peer = new WaterTubeNativePeer({
    sessionId: id, pin: '482617', viewOnly: true, iceServers: [], connectTimeoutMs: 180000,
    onSignal: packet => signals.push(packet),
    onStatus: state => { if (state === 'awaiting-approval') waiting = true; },
    onApproved: () => { error = new Error('Unexpected host consent'); },
    onFrame: () => { error = new Error('Frame received before approval'); },
    onError: msg => { if (!pending) error = new Error(msg); }
  });
  try {
    await peer.start();
    const start = Date.now();
    while (peer.pc?.iceGatheringState !== 'complete' && Date.now() - start < 5000 && !error) await delay(20);
    if (error) throw error;
    assert.equal(signals.filter(s => s.type === 'offer').length, 1);
    assert.ok(signals.some(s => s.type === 'candidate'));
    assert.ok(signals.every(p => !('pin' in p) && !('passcode' in p)));
    const invalid = signals.map(packet => packet.type === 'offer' ? { ...packet, type: 'answer' } : packet);
    proc = spawn(exe, [], { cwd: dir, windowsHide: true, stdio: ['pipe', 'pipe', 'inherit'] });
    exited = once(proc, 'exit');
    timeout = setTimeout(() => proc.kill(), 50000);
    const output = readline.createInterface({ input: proc.stdout });
    proc.stdin.write(encode(id, invalid) + '\n' + encode(id, signals) + '\n');
    for await (const line of output) {
      if (line === 'INVALID_REJECTED') rejected = true;
      else if (line.startsWith('WT1.')) {
        assert.ok(rejected, 'Invalid code did not get rejected first');
        for (const packet of decode(line, id)) await peer.handleSignal(packet);
      } else if (line === 'PENDING') {
        assert.ok(waiting && peer.paired && !peer.approved && !peer.canControl && !peer.closed);
        assert.equal(peer.pin, '');
        assert.equal(peer.setStream('unlimited'), false);
        pending = true;
        proc.stdin.end('DECLINE\n');
      } else if (line === 'DECLINED') declined = true;
      else throw new Error('Unexpected fixture response');
      if (error) throw error;
    }
    const [code] = await exited;
    if (error) throw error;
    assert.equal(code, 0);
    assert.ok(rejected && pending && declined && !peer.approved);
    const shutdown = Date.now();
    while (!peer.closed && Date.now() - shutdown < 10000) await delay(20);
    assert.ok(peer.closed, 'Browser channel remained open after native refusal');
    assert.ok(!fs.existsSync(path.join(dir, 'data')), 'Preview wrote application settings');
    console.log('[manual-interop] WT1 rejection, manual ICE, encrypted PIN, pending consent and refusal passed');
  } finally {
    clearTimeout(timeout);
    peer.close();
    if (proc && proc.exitCode === null && proc.signalCode === null) {
      proc.stdin.end();
      proc.kill();
      await exited;
    }
  }
}

async function main() {
  const parent = fs.realpathSync(os.tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'wt-manual-'));
  try {
    stagePeerRuntime(dir);
    await exercise(dir);
  } finally {
    if (path.dirname(fs.realpathSync(dir)) === parent && path.basename(dir).startsWith('wt-manual-')) {
      fs.rmSync(dir, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

main().then(() => process.exit(0), e => { console.error(e); process.exit(1); });
