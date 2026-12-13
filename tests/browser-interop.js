'use strict';

// Optional cross-implementation test. Set NODE_PATH to a development-only
// installation of @roamhq/wrtc (tested with 0.10.0). No browser or GUI required.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');
const { once } = require('node:events');
const { spawn } = require('node:child_process');
const { nativeDir, compile } = require('../scripts/build-native');
const { stagePeerRuntime } = require('../scripts/peer-runtime');
if (process.platform !== 'win32') {
  console.log('[browser] Native interoperability test requires Windows x64');
  process.exit(0);
}
try { require.resolve('@roamhq/wrtc'); }
catch {
  console.log('[browser] Optional libwebrtc test skipped. Set NODE_PATH to a directory containing @roamhq/wrtc.');
  process.exit(0);
}
globalThis.RTCPeerConnection = require('@roamhq/wrtc').RTCPeerConnection;
require('../public/js/native-peer');

async function run() {
  const parent = fs.realpathSync(os.tmpdir());
  const temp = fs.mkdtempSync(path.join(parent, 'wt-browser-'));
  const exe = path.join(temp, 'BrowserPeerFixture.exe');
  let proc, peer;
  try {
    stagePeerRuntime(temp);
    compile(exe, [path.join(nativeDir, 'PeerTransport.cs'), path.join(__dirname, 'BrowserPeerFixture.cs')],
      ['/target:exe', '/r:System.Web.Extensions.dll']);
    proc = spawn(exe, [], { cwd: temp, windowsHide: true, stdio: ['pipe', 'pipe', 'inherit'] });
    let limit;
    await new Promise((resolve, reject) => {
      const timeout = setTimeout(() => reject(new Error('Browser interoperability timeout')), 25000);
      proc.once('error', reject);
      proc.once('exit', () => reject(new Error('Fixture stopped unexpectedly')));
      peer = new WaterTubeNativePeer({
        sessionId: 'browser-test', pin: '123456',
        onSignal(packet) {
          if (packet.type === 'offer') limit = Number(/a=max-message-size:(\d+)/.exec(packet.sdp)?.[1] || 65536);
          proc.stdin.write(JSON.stringify(packet) + '\n');
        },
        onError: message => reject(new Error(message)),
        onApproved({ control }) {
          assert.equal(control, false);
          assert.equal(peer.sendInput({ type: 'move', x: 0.4, y: 0.3 }), false);
          assert.equal(peer.setStream('unlimited', 144, 1), true);
        },
        onFrame(jpeg, w, h) {
          assert.equal(w, 1920);
          assert.equal(h, 1080);
          assert.equal(jpeg.length, 700000);
          for (let i = 0; i < jpeg.length; ++i) assert.equal(jpeg[i], i % 251);
          clearTimeout(timeout);
          resolve();
        }
      });
      readline.createInterface({ input: proc.stdout }).on('line', line => {
        const packet = JSON.parse(line);
        if (packet.state === 'failed') reject(new Error('Native peer failed'));
        if (packet.type) peer.handleSignal(packet);
      });
      peer.start().catch(reject);
    });
    console.log('[browser] Native and libwebrtc peers exchanged 700000 bytes, SDP maximum ' + limit);
  } finally {
    peer?.close();
    if (proc && proc.exitCode === null) {
      proc.stdin.end();
      await once(proc, 'exit');
    }
    if (path.dirname(fs.realpathSync(temp)) === parent && path.basename(temp).startsWith('wt-browser-')) {
      fs.rmSync(temp, { recursive: true, force: true, maxRetries: 3 });
    }
  }
}

run().then(() => process.exit(0), error => { console.error(error); process.exit(1); });
