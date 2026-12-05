const assert = require('assert');
const fs = require('fs');
const net = require('net');
const path = require('path');
const http = require('http');
const { HostBridge, buildWolPacket } = require('../server/host-bridge');
const { createSignalingServer } = require('../server/signaling-server');

function httpGet(url) {
  return new Promise((resolve, reject) => {
    http.get(url, (res) => {
      let body = '';
      res.on('data', (d) => (body += d));
      res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, body }));
    }).on('error', reject);
  });
}

function connectWs(url) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url);
    const queue = [];
    const waiters = [];
    ws.addEventListener('message', (ev) => {
      const parsed = JSON.parse(ev.data);
      if (waiters.length > 0) waiters.shift()(parsed);
      else queue.push(parsed);
    });
    ws.nextMsg = (timeoutMs = 3000) =>
      new Promise((res, rej) => {
        if (queue.length > 0) return res(queue.shift());
        const t = setTimeout(() => rej(new Error('WS message timeout')), timeoutMs);
        waiters.push((m) => {
          clearTimeout(t);
          res(m);
        });
      });
    ws.addEventListener('open', () => resolve(ws));
    ws.addEventListener('error', (e) => reject(new Error('WS error')));
  });
}

(async () => {
  const root = path.resolve(__dirname, '..');
  console.log(`1. Checking built artifacts & native bridge (${process.platform})...`);
  if (process.platform === 'win32') {
    assert(fs.existsSync(path.join(root, 'native', 'WaterTubeHost.exe')), 'WaterTubeHost.exe missing');
    assert(fs.existsSync(path.join(root, 'assets', 'icon.ico')), 'assets/icon.ico missing');
  }
  assert(
    fs.existsSync(path.join(root, 'public', 'icon.svg')) || fs.existsSync(path.join(root, 'icon.svg')),
    'icon.svg missing'
  );

  const bridge = new HostBridge({ rootDir: root });
  const monitors = await bridge.getMonitors();
  assert(Array.isArray(monitors) && monitors.length >= 1, 'Expected at least 1 monitor');
  assert(typeof monitors[0].width === 'number' && monitors[0].width > 0, 'Monitor width invalid');
  console.log(`   OK: Detected ${monitors.length} monitor(s), primary=${monitors[0].width}x${monitors[0].height}`);

  console.log('2. Checking Wake-on-LAN 102-byte magic packet...');
  const wol = buildWolPacket('AA:BB:CC:11:22:33');
  assert.strictEqual(wol.length, 102, 'WOL packet must be 102 bytes');
  for (let i = 0; i < 6; i++) assert.strictEqual(wol[i], 0xff);
  assert.strictEqual(wol.subarray(6, 12).toString('hex'), 'aabbcc112233');
  assert.strictEqual(wol.subarray(96, 102).toString('hex'), 'aabbcc112233');
  console.log('   OK: WOL magic packet verified.');

  console.log('3. Starting zero-dependency signaling server (token-protected)...');
  const srv = createSignalingServer({ port: 0, token: 'wt-secret-token', rootDir: root, hostBridge: bridge });
  const info = await srv.start(false);
  const baseUrl = `http://127.0.0.1:${info.port}`;

  try {
    const htmlRes = await httpGet(`${baseUrl}/`);
    assert.strictEqual(htmlRes.status, 200);
    assert(htmlRes.body.includes('data-quality="unlimited"'), 'Missing unlimited quality tier button');
    assert(htmlRes.body.includes('让画质自己飞，不限制'), 'Missing hover tooltip copy 让画质自己飞，不限制');
    assert(htmlRes.body.includes('不限制'), 'Missing 不限制 label');

    const iconRes = await httpGet(`${baseUrl}/icon.svg`);
    assert.strictEqual(iconRes.status, 200);

    const apiRes = await httpGet(`${baseUrl}/api/info`);
    assert.strictEqual(apiRes.status, 200);
    const apiJson = JSON.parse(apiRes.body);
    assert.strictEqual(apiJson.tokenRequired, true);
    console.log('   OK: HTTP static UI, tooltip copy, icon.svg, and /api/info verified.');

    console.log('4. Verifying WebSocket token enforcement + Host/Controller pairing & SDP relay...');
    const badWs = await connectWs(`ws://127.0.0.1:${info.port}/ws?token=wrong`);
    const badWelcome = await badWs.nextMsg();
    assert.strictEqual(badWelcome.authenticated, false);
    badWs.send(JSON.stringify({ type: 'list-peers' }));
    const errReply = await badWs.nextMsg();
    assert.strictEqual(errReply.type, 'error');
    badWs.close();

    const hostWs = await connectWs(`ws://127.0.0.1:${info.port}/ws?token=wt-secret-token`);
    const hw = await hostWs.nextMsg();
    assert.strictEqual(hw.authenticated, true);
    hostWs.send(JSON.stringify({
      type: 'register-host',
      deviceId: '826419503',
      passcode: '694210',
      hostname: 'TEST-HOST',
      monitors
    }));
    const regAck = await hostWs.nextMsg();
    assert.strictEqual(regAck.type, 'host-registered');
    await hostWs.nextMsg(); // peers-list

    const ctrlWs = await connectWs(`ws://127.0.0.1:${info.port}/ws?token=wt-secret-token`);
    await ctrlWs.nextMsg(); // welcome
    ctrlWs.send(JSON.stringify({ type: 'connect-request', targetId: '826419503', passcode: '694210', mode: 'desktop' }));
    const accepted = await ctrlWs.nextMsg();
    assert.strictEqual(accepted.type, 'connect-accepted');
    const incoming = await hostWs.nextMsg();
    assert.strictEqual(incoming.type, 'incoming-session');
    assert.strictEqual(accepted.sessionId, incoming.sessionId);

    ctrlWs.send(JSON.stringify({ type: 'signal', sessionId: accepted.sessionId, payload: { type: 'offer', sdp: { type: 'offer', sdp: 'v=0' } } }));
    const relayed = await hostWs.nextMsg();
    assert.strictEqual(relayed.type, 'signal');
    assert.strictEqual(relayed.payload.type, 'offer');

    hostWs.close();
    ctrlWs.close();
    console.log('   OK: WebSocket token auth, passcode pairing, and SDP relay verified.');

    console.log('5. Verifying TCP port-forwarding HostBridge primitives...');
    const echoServer = net.createServer((s) => s.pipe(s));
    await new Promise((r) => echoServer.listen(0, '127.0.0.1', r));
    const echoPort = echoServer.address().port;

    const received = await new Promise((resolve, reject) => {
      const chunks = [];
      bridge.openTargetTcp(
        'test-conn-1',
        '127.0.0.1',
        echoPort,
        (cid, buf) => {
          chunks.push(buf.toString('utf8'));
          if (chunks.join('') === 'WATERTUBE_OK') {
            bridge.closeTargetTcp(cid);
            resolve(chunks.join(''));
          }
        },
        (cid, err) => {
          if (err) reject(new Error(err));
        }
      );
      setTimeout(() => bridge.writeTargetTcp('test-conn-1', Buffer.from('WATERTUBE_OK')), 50);
    });
    assert.strictEqual(received, 'WATERTUBE_OK');
    echoServer.close();
    console.log('   OK: TCP port-tunnel forwarding verified.');
  } finally {
    await srv.stop();
  }

  console.log('\nALL VERIFICATION CHECKS PASSED!');
})();
