const assert = require('assert');
const fs = require('fs');
const net = require('net');
const path = require('path');
const http = require('http');
const { HostBridge, buildWolPacket } = require('../server/host-bridge');
const { createSignalingServer } = require('../server/signaling-server');
const { AutoUpdater } = require('../server/updater');

function httpRequest(url, method = 'GET', jsonBody = null) {
  return new Promise((resolve, reject) => {
    const u = new URL(url);
    const req = http.request(
      {
        hostname: u.hostname,
        port: u.port,
        path: u.pathname + u.search,
        method,
        headers: jsonBody ? { 'Content-Type': 'application/json' } : {}
      },
      (res) => {
        let body = '';
        res.on('data', (d) => (body += d));
        res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, body }));
      }
    );
    req.on('error', reject);
    if (jsonBody) req.write(JSON.stringify(jsonBody));
    req.end();
  });
}

function httpGet(url) {
  return httpRequest(url, 'GET');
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

    console.log('6. Verifying Auto-Updater (mock release feed, SHA-256 download & active-session guard)...');
    const mockPayload = Buffer.from('MZ-WATERTUBE-MOCK-SETUP-BINARY-999');
    const mockServer = http.createServer((req, res) => {
      if (req.url === '/releases/latest') {
        const port = mockServer.address().port;
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end(
          JSON.stringify({
            tag_name: 'v9.9.9',
            html_url: 'https://github.com/Watertube-bilibili/watertube-remote/releases/tag/v9.9.9',
            body: 'Mock v9.9.9 update for automated test',
            assets: [
              {
                name: 'WaterTube-Remote-Win64-Setup.exe',
                size: mockPayload.length,
                browser_download_url: `http://127.0.0.1:${port}/dl/WaterTube-Remote-Win64-Setup.exe`
              }
            ]
          })
        );
        return;
      }
      if (req.url === '/dl/WaterTube-Remote-Win64-Setup.exe') {
        res.writeHead(200, { 'Content-Type': 'application/octet-stream', 'Content-Length': String(mockPayload.length) });
        res.end(mockPayload);
        return;
      }
      res.writeHead(404);
      res.end('Not found');
    });
    await new Promise((r) => mockServer.listen(0, '127.0.0.1', r));
    const mockFeedUrl = `http://127.0.0.1:${mockServer.address().port}/releases/latest`;
    const tmpUpdRoot = path.join(root, 'dist', '_verify_updater_tmp');
    fs.rmSync(tmpUpdRoot, { recursive: true, force: true });
    fs.mkdirSync(tmpUpdRoot, { recursive: true });

    const updater = new AutoUpdater({ rootDir: tmpUpdRoot, currentVersion: '1.1.0', platform: 'win32', feedUrl: mockFeedUrl });
    const updSrv = createSignalingServer({ port: 0, rootDir: root, hostBridge: bridge, updater, autoCheckOnStart: false });
    const updInfo = await updSrv.start(false);
    const updBase = `http://127.0.0.1:${updInfo.port}`;
    try {
      const chk = JSON.parse((await httpRequest(`${updBase}/api/host/update/check`, 'POST', {})).body);
      assert.strictEqual(chk.state, 'available');
      assert.strictEqual(chk.latestVersion, '9.9.9');
      assert.strictEqual(chk.assetName, 'WaterTube-Remote-Win64-Setup.exe');

      const dl = JSON.parse((await httpRequest(`${updBase}/api/host/update/download`, 'POST', {})).body);
      assert.strictEqual(dl.state, 'ready');
      assert.strictEqual(dl.progressPct, 100);
      assert(dl.sha256 && dl.sha256.length === 64, 'Missing SHA-256 checksum');
      assert(fs.existsSync(dl.downloadedPath), 'Downloaded update binary missing on disk');

      const blocked = await httpRequest(`${updBase}/api/host/update/apply`, 'POST', { activeSession: true });
      assert.strictEqual(blocked.status, 409);
      assert(JSON.parse(blocked.body).error.includes('绝不强行打断'));
    } finally {
      await updSrv.stop();
      mockServer.close();
      fs.rmSync(tmpUpdRoot, { recursive: true, force: true });
    }
    console.log('   OK: Auto-Updater check, download, SHA-256 & active-session guard verified.');

    console.log('7. Verifying 3-Node Relay Handoff ("接力远控" A -> B -> C -> A, single-use baton & allowRelay guard)...');
    const wsUrl = `ws://127.0.0.1:${info.port}/ws?token=wt-secret-token`;
    const hostR = await connectWs(wsUrl);
    await hostR.nextMsg();
    hostR.send(JSON.stringify({ type: 'register-host', deviceId: '991100221', passcode: '123456', hostname: 'HOST-H', allowRelay: true, monitors }));
    await hostR.nextMsg(); // host-registered
    await hostR.nextMsg(); // peers-list

    const ctrlA = await connectWs(wsUrl);
    await ctrlA.nextMsg();
    ctrlA.send(JSON.stringify({ type: 'register-host', deviceId: '991100222', passcode: '111111', hostname: 'CTRL-A', monitors }));
    await ctrlA.nextMsg(); // host-registered

    const ctrlB = await connectWs(wsUrl);
    await ctrlB.nextMsg();
    ctrlB.send(JSON.stringify({ type: 'register-host', deviceId: '991100223', passcode: '222222', hostname: 'CTRL-B', monitors }));
    await ctrlB.nextMsg(); // host-registered

    const ctrlC = await connectWs(wsUrl);
    await ctrlC.nextMsg();
    ctrlC.send(JSON.stringify({ type: 'register-host', deviceId: '991100224', passcode: '333333', hostname: 'CTRL-C', monitors }));
    await ctrlC.nextMsg(); // host-registered

    // Helper to wait for a specific message type (skipping broadcast peers-list)
    async function nextOfType(ws, expectedType) {
      for (let i = 0; i < 12; i++) {
        const m = await ws.nextMsg();
        if (m.type === expectedType) return m;
      }
      throw new Error(`Did not receive ${expectedType}`);
    }

    // A connects to H
    ctrlA.send(JSON.stringify({ type: 'connect-request', targetId: '991100221', passcode: '123456', ctrlDeviceId: '991100222', ctrlHostname: 'CTRL-A' }));
    const accA = await nextOfType(ctrlA, 'connect-accepted');
    const incA = await nextOfType(hostR, 'incoming-session');
    assert.strictEqual(accA.relayChain.length, 1);
    assert.strictEqual(incA.sessionId, accA.sessionId);

    // A hands off directly to B
    ctrlA.send(JSON.stringify({ type: 'relay-handoff', sessionId: accA.sessionId, targetDeviceId: '991100223' }));
    const offerB = await nextOfType(ctrlB, 'relay-offer');
    await nextOfType(ctrlA, 'relay-sent');
    assert.strictEqual(offerB.nextHop, 2);

    ctrlB.send(JSON.stringify({ type: 'relay-accept', batonCode: offerB.batonCode, deviceId: '991100223', hostname: 'CTRL-B' }));
    const handedOffA = await nextOfType(ctrlA, 'relay-handed-off');
    const accB = await nextOfType(ctrlB, 'connect-accepted');
    const incB = await nextOfType(hostR, 'incoming-session');
    assert.strictEqual(accB.isRelayHandoff, true);
    assert.strictEqual(accB.relayChain.length, 2);
    assert.strictEqual(incB.isRelayHandoff, true);
    assert.strictEqual(handedOffA.nextDeviceId, '991100223');

    // Verify B <-> H SDP signal relay works on handed-off session
    ctrlB.send(JSON.stringify({ type: 'signal', sessionId: accB.sessionId, payload: { type: 'offer', sdp: { sdp: 'v=0' } } }));
    const relayedB = await nextOfType(hostR, 'signal');
    assert.strictEqual(relayedB.sessionId, accB.sessionId);

    // B generates open baton code -> C claims it -> single-use check
    ctrlB.send(JSON.stringify({ type: 'relay-create-baton', sessionId: accB.sessionId }));
    const createdBaton = await nextOfType(ctrlB, 'relay-baton-created');
    ctrlC.send(JSON.stringify({ type: 'relay-accept', batonCode: createdBaton.batonCode, deviceId: '991100224', hostname: 'CTRL-C' }));
    await nextOfType(ctrlB, 'relay-handed-off');
    const accC = await nextOfType(ctrlC, 'connect-accepted');
    await nextOfType(hostR, 'incoming-session');
    assert.strictEqual(accC.relayChain.length, 3);

    // Reusing baton must fail
    ctrlA.send(JSON.stringify({ type: 'relay-accept', batonCode: createdBaton.batonCode, deviceId: '991100222', hostname: 'CTRL-A' }));
    await nextOfType(ctrlA, 'relay-error');

    // C hands off back to A -> hop 4!
    ctrlC.send(JSON.stringify({ type: 'relay-handoff', sessionId: accC.sessionId, targetDeviceId: '991100222' }));
    const offerBackA = await nextOfType(ctrlA, 'relay-offer');
    ctrlA.send(JSON.stringify({ type: 'relay-accept', batonCode: offerBackA.batonCode, deviceId: '991100222', hostname: 'CTRL-A' }));
    const accBackA = await nextOfType(ctrlA, 'connect-accepted');
    await nextOfType(hostR, 'incoming-session');
    assert.strictEqual(accBackA.relayChain.length, 4);

    // Host disables relay permission -> further relay-create-baton must be rejected
    hostR.send(JSON.stringify({ type: 'update-host', allowRelay: false }));
    await new Promise((r) => setTimeout(r, 40));
    ctrlA.send(JSON.stringify({ type: 'relay-create-baton', sessionId: accBackA.sessionId }));
    await nextOfType(ctrlA, 'relay-error');

    hostR.close(); ctrlA.close(); ctrlB.close(); ctrlC.close();
    console.log('   OK: 3-Node Relay Handoff (A -> B -> C -> A), single-use baton & allowRelay guard verified.');

    console.log('8. Verifying Ultra File integration, native-win32 session relay & Win64/Win7 v1.2.0 packages...');
    const ufRes = await httpRequest(`http://127.0.0.1:${info.port}/js/ultra-file.js`);
    assert.strictEqual(ufRes.status, 200);
    assert(ufRes.body.includes('ultra-file-v1'), 'ultra-file.js missing ultra-file-v1 protocol');

    const nativeHost = await connectWs(wsUrl);
    await nativeHost.nextMsg();
    nativeHost.send(JSON.stringify({
      type: 'register-host',
      deviceId: '991100881',
      passcode: '654321',
      hostname: 'WIN7-NATIVE',
      clientType: 'native-win32',
      allowRelay: true,
      monitors
    }));
    await nativeHost.nextMsg(); // host-registered

    const webCtrl = await connectWs(wsUrl);
    await webCtrl.nextMsg();
    webCtrl.send(JSON.stringify({
      type: 'connect-request',
      targetId: '991100881',
      passcode: '654321',
      ctrlDeviceId: '991100882',
      ctrlHostname: 'WEB-CTRL'
    }));
    const nAcc = await nextOfType(webCtrl, 'connect-accepted');
    await nextOfType(nativeHost, 'incoming-session');
    assert.strictEqual(nAcc.clientType, 'native-win32');

    // Relay native-frame, native-input, native-meta, native-bulk
    nativeHost.send(JSON.stringify({ type: 'native-frame', sessionId: nAcc.sessionId, payload: { jpegB64: 'AA==', width: 1280, height: 720 } }));
    const rFrame = await nextOfType(webCtrl, 'native-frame');
    assert.strictEqual(rFrame.payload.width, 1280);

    webCtrl.send(JSON.stringify({ type: 'native-input', sessionId: nAcc.sessionId, payload: { kind: 'mouse', action: 'move', x: 0.5, y: 0.5 } }));
    const rInput = await nextOfType(nativeHost, 'native-input');
    assert.strictEqual(rInput.payload.kind, 'mouse');

    nativeHost.send(JSON.stringify({ type: 'native-meta', sessionId: nAcc.sessionId, payload: { codec: 'native-gdi-jpeg' } }));
    const rMeta = await nextOfType(webCtrl, 'native-meta');
    assert.strictEqual(rMeta.payload.codec, 'native-gdi-jpeg');

    webCtrl.send(JSON.stringify({ type: 'native-bulk', sessionId: nAcc.sessionId, payload: { kind: 'clipboard-text', text: 'ultra-file-test' } }));
    const rBulk = await nextOfType(nativeHost, 'native-bulk');
    assert.strictEqual(rBulk.payload.text, 'ultra-file-test');

    nativeHost.close();
    webCtrl.close();

    const distFiles = [
      'WaterTube-Remote-Win64-Setup.exe',
      'WaterTube-Remote-Win7-Setup.exe',
      'WaterTube-Remote-Win64-Portable.zip',
      'WaterTube-Remote-Win7-Portable.zip'
    ];
    for (const f of distFiles) {
      const p = path.join(root, 'dist', f);
      assert(fs.existsSync(p) && fs.statSync(p).size > 10000, `Missing or empty package: ${f}`);
    }
    console.log('   OK: Ultra File serving, native-win32 relay (frame/input/meta/bulk) & Win64/Win7 dist packages verified.');
  } finally {
    await srv.stop();
  }

  console.log('\nALL VERIFICATION CHECKS PASSED!');
})();
