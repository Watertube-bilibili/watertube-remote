'use strict';

// This test only exchanges synthetic messages via an ephemeral loopback port.
// No capture, input, external ICE server, or OS bridge is involved.
const assert = require('node:assert/strict');
const test = require('node:test');
const crypto = require('node:crypto');
const { createSignalingServer } = require('../server/signaling-server');

const transport = 'rtc-v1';
const token = crypto.randomBytes(24).toString('hex');
const turnSecret = crypto.randomBytes(32).toString('hex');

async function connect(url) {
  const socket = new WebSocket(url);
  const pending = [];
  const queue = [];
  socket.onmessage = ({ data }) => {
    const msg = JSON.parse(data);
    if (pending.length) pending.shift()(msg);
    else queue.push(msg);
  };
  function read() {
    if (queue.length) return Promise.resolve(queue.shift());
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Missing server response')), 3000);
      pending.push((msg) => { clearTimeout(timer); resolve(msg); });
    });
  }
  const peer = {
    send(msg) { socket.send(JSON.stringify(msg)); },
    async expect(type) {
      let next = await read();
      while (next.type === 'peers-list' && type !== 'peers-list') next = await read();
      assert.equal(next.type, type);
      return next;
    },
    close() { socket.close(); }
  };
  const hello = await peer.expect('welcome');
  assert.equal(hello.authenticated, false);
  assert.ok(hello.transports.includes(transport));
  peer.id = hello.peerId;
  peer.send({ type: 'auth', token });
  await peer.expect('auth-ok');
  return peer;
}

async function fixture(t, extra) {
  const server = createSignalingServer({
    bindHost: '127.0.0.1', port: 0, token, turnHost: 'turn.example.test', turnSecret, ...extra
  });
  const { port } = await server.start();
  t.after(() => server.stop());
  return { base: 'http://127.0.0.1:' + port, join: () => connect('ws://127.0.0.1:' + port + '/ws') };
}

async function register(peer, deviceId = '123456789', extra = {}) {
  peer.send({ type: 'register-host', transport, deviceId, passcode: '246810', allowRelay: true, ...extra });
  await peer.expect('host-registered');
}

const dial = { type: 'connect-request', transport, targetId: '123456789', passcode: '246810', ctrlHostname: 'Sample' };

test('standalone service has no local management, OS or TURN HTTP APIs', async (t) => {
  assert.throws(() => createSignalingServer({ bindHost: '0.0.0.0', token: '' }), /SIGNAL_TOKEN/);
  assert.throws(() => createSignalingServer({ token: '', turnHost: 'turn.example.test', turnSecret }), /SIGNAL_TOKEN/);
  const { base, join } = await fixture(t);
  const info = await (await fetch(base + '/api/info')).json();
  assert.equal(info.tokenRequired, true);
  assert.equal(info.isLoopbackCaller, false);
  for (const endpoint of ['/api/host/state', '/api/turn-credentials', '/api/host/update/status']) {
    assert.equal((await fetch(base + endpoint)).status, 404);
  }
  assert.equal((await fetch(base + '/api/host/command', { method: 'POST' })).status, 405);
  assert.equal((await fetch(base + '/%')).status, 400);
  const ctrl = await join();
  ctrl.send(null);
  ctrl.send({ type: 'ping', ts: 123 });
  assert.equal((await ctrl.expect('pong')).ts, 123);
});

function checkIce(message) {
  const [stun, turn] = message.rtcIceServers;
  assert.equal(stun, 'stun:turn.example.test:3478');
  assert.equal(message.transport, transport);
  assert.ok(!JSON.stringify(message).includes(turnSecret));
  const match = /^turn:([^:]+):([^@]+)@turn\.example\.test:3478$/.exec(turn);
  assert.ok(match);
  const username = decodeURIComponent(match[1]);
  const expiry = Number(username.split(':')[0]) - Date.now() / 1000;
  assert.ok(expiry > 3500 && expiry <= 3600);
  assert.equal(decodeURIComponent(match[2]),
    crypto.createHmac('sha1', turnSecret).update(username).digest('base64'));
}

test('only a registered native host can opt in to blank PIN requests and revoke them', async (t) => {
  const { join } = await fixture(t);
  const host = await join();
  const ctrl = await join();
  const blank = { ...dial, passcode: '' };
  await register(host, dial.targetId, { pinOptional: true });
  assert.equal((await ctrl.expect('peers-list')).peers[0].pinOptional, true);
  async function pair(request) {
    ctrl.send(request);
    const { sessionId } = await ctrl.expect('connect-accepted');
    assert.equal((await host.expect('incoming-session')).sessionId, sessionId);
    host.send({ type: 'end-session', sessionId });
    await ctrl.expect('session-ended');
  }
  await pair(blank);
  await pair(dial);
  ctrl.send({ type: 'update-host', pinOptional: false });
  await pair(blank);

  host.send({ type: 'update-host', pinOptional: false });
  assert.equal((await ctrl.expect('peers-list')).peers[0].pinOptional, false);
  for (let i = 0; i < 6; i++) {
    ctrl.send(blank);
    assert.match((await ctrl.expect('connect-rejected')).reason, /需要连接密码/);
  }
  await pair(dial);
  host.send({ type: 'update-host', pinOptional: true });
  assert.equal((await ctrl.expect('peers-list')).peers[0].pinOptional, true);
  await pair(blank);

  const web = await join();
  await register(web, '456789123', { transport: undefined, pinOptional: true });
  const list = await ctrl.expect('peers-list');
  assert.equal(list.peers.find(p => p.deviceId === '456789123').pinOptional, false);
  ctrl.send({ ...blank, targetId: '456789123', transport: undefined });
  await ctrl.expect('connect-rejected');
});

test('pairing gates, role-specific SDP, scoped ICE, no WS audio/video or input fallback', async (t) => {
  const { join } = await fixture(t, { allowLegacyFrames: true });
  const host = await join();
  const client = await join();
  const outsider = await join();
  await register(host);
  outsider.send({ type: 'register-host', transport, deviceId: dial.targetId, passcode: '000000' });
  await outsider.expect('error');
  outsider.send({ type: 'update-host', passcode: '000000' });
  client.send({ ...dial, transport: undefined });
  await client.expect('connect-rejected');
  client.send({ ...dial, passcode: '000000' });
  await client.expect('connect-rejected');
  client.send(dial);
  const accepted = await client.expect('connect-accepted');
  const incoming = await host.expect('incoming-session');
  checkIce(accepted);
  checkIce(incoming);
  assert.notDeepEqual(accepted.rtcIceServers, incoming.rtcIceServers);
  assert.equal(incoming.ctrlHostname, dial.ctrlHostname);
  const { sessionId } = accepted;
  assert.equal(sessionId, incoming.sessionId);
  const offer = { type: 'signal', sessionId, payload: { type: 'offer', sdp: 'v=0\r\n' } };
  const answer = { type: 'signal', sessionId, payload: { type: 'answer', sdp: 'v=0\r\n' } };
  const candidate = { type: 'signal', sessionId, payload: {
    type: 'candidate', candidate: 'candidate:1 1 UDP 1 192.0.2.1 5678 typ host', mid: '0'
  } };

  outsider.send(offer);
  outsider.send({ type: 'end-session', sessionId });
  outsider.send(dial);
  await outsider.expect('connect-rejected');
  host.send(offer);
  host.send({ type: 'native-frame', sessionId, payload: {} });
  client.send(answer);
  client.send({ ...offer, payload: { type: 'offer', sdp: 7 } });
  client.send({ type: 'native-input', sessionId, payload: {} });
  client.send({ type: 'native-bulk', sessionId, payload: {} });
  client.send({ ...candidate, payload: { type: 'candidate', mid: {}, candidate: '' } });
  client.send(offer);
  assert.deepEqual(await host.expect('signal'), { ...offer, fromPeerId: client.id });
  host.send(answer);
  assert.deepEqual(await client.expect('signal'), { ...answer, fromPeerId: host.id });
  client.send(candidate);
  host.send(candidate);
  assert.deepEqual(await host.expect('signal'), { ...candidate, fromPeerId: client.id });
  assert.deepEqual(await client.expect('signal'), { ...candidate, fromPeerId: host.id });

  client.send({ type: 'end-session', sessionId });
  assert.equal((await host.expect('session-ended')).sessionId, sessionId);
  client.send(candidate);
  client.send(dial);
  assert.notEqual((await host.expect('incoming-session')).sessionId, sessionId);
  client.close();
  await host.expect('session-ended');
});

test('handoff is connection-bound, rotates session ID and credentials, and invalidates old access', async (t) => {
  const { join } = await fixture(t);
  const [host, first, next, outsider] = await Promise.all([join(), join(), join(), join()]);
  await register(host);
  await register(next, '123456780');
  first.send(dial);
  const old = await first.expect('connect-accepted');
  await host.expect('incoming-session');
  first.send({ type: 'relay-handoff', sessionId: old.sessionId, targetDeviceId: '123456780' });
  await first.expect('relay-sent');
  const { batonCode } = await next.expect('relay-offer');
  const claim = { type: 'relay-accept', transport, deviceId: '123456780', batonCode };
  outsider.send(claim);
  await outsider.expect('relay-error');
  next.send(claim);
  const accepted = await next.expect('connect-accepted');
  assert.equal((await host.expect('session-ended')).sessionId, old.sessionId);
  const incoming = await host.expect('incoming-session');
  assert.equal(incoming.isRelayHandoff, true);
  assert.equal(incoming.sessionId, accepted.sessionId);
  assert.notEqual(old.sessionId, accepted.sessionId);
  assert.notDeepEqual(old.rtcIceServers, accepted.rtcIceServers);
  checkIce(incoming);
  checkIce(accepted);
  await first.expect('relay-handed-off');
  next.send(claim);
  await next.expect('relay-error');
  first.send({ type: 'end-session', sessionId: accepted.sessionId });
  next.send({ type: 'end-session', sessionId: accepted.sessionId });
  await host.expect('session-ended');
});

test('web clients still exchange RTCSessionDescription and RTCIceCandidate JSON', async (t) => {
  const { join } = await fixture(t);
  const host = await join();
  const client = await join();
  await register(host, dial.targetId, { transport: undefined });
  client.send({ ...dial, transport: undefined });
  const { sessionId } = await client.expect('connect-accepted');
  await host.expect('incoming-session');
  for (const payload of [
    { type: 'offer', sdp: { type: 'offer', sdp: 'v=0' } },
    { type: 'ice', candidate: { candidate: 'candidate:2 1 UDP 1 192.0.2.2 1234 typ host', sdpMid: '0' } }
  ]) {
    client.send({ type: 'signal', sessionId, payload });
    assert.deepEqual((await host.expect('signal')).payload, payload);
  }
});

function openRelay(url, ticket) {
  const socket = new WebSocket(url);
  socket.binaryType = 'arraybuffer';
  const queue = [];
  const listeners = [];
  function put(value) {
    if (listeners.length) listeners.shift()(value);
    else queue.push(value);
  }
  socket.onopen = () => socket.send(JSON.stringify({ type: 'relay-auth', ticket }));
  socket.onmessage = ({ data }) => put(typeof data === 'string' ? JSON.parse(data) : Buffer.from(data));
  socket.onclose = ({ code }) => put({ closed: code });
  return {
    socket,
    next() {
      if (queue.length) return Promise.resolve(queue.shift());
      return new Promise((resolve, reject) => {
        const deadline = setTimeout(() => reject(new Error('No relay response')), 3000);
        listeners.push((message) => { clearTimeout(deadline); resolve(message); });
      });
    }
  };
}

async function startRelay(url, host, ctrl, accepted, incoming) {
  const { sessionId, tcpRelayTicket } = accepted;
  assert.match(tcpRelayTicket, /^[0-9a-f]{64}$/);
  assert.notEqual(tcpRelayTicket, incoming.tcpRelayTicket);
  const request = { type: 'signal', sessionId, payload: { type: 'tcp-fallback' } };
  const reply = { type: 'signal', sessionId, payload: { type: 'tcp-ready', fingerprint: 'a'.repeat(64) } };
  host.send(request);
  ctrl.send(reply);
  ctrl.send(request);
  assert.deepEqual((await host.expect('signal')).payload, request.payload);
  host.send({ ...reply, payload: { type: 'tcp-ready', fingerprint: 'bad' } });
  host.send(reply);
  assert.deepEqual((await ctrl.expect('signal')).payload, reply.payload);

  const left = openRelay(url, tcpRelayTicket);
  const right = openRelay(url, incoming.tcpRelayTicket);
  assert.deepEqual(await left.next(), { type: 'relay-ready' });
  assert.deepEqual(await right.next(), { type: 'relay-ready' });
  return [left, right];
}

test('TCP relay requires a token and TLS on public interfaces', () => {
  assert.throws(() => createSignalingServer({ token: '', tcpRelay: true }), /SIGNAL_TOKEN/);
  assert.throws(() => createSignalingServer({
    token, tcpRelay: true, bindHost: '0.0.0.0', certFile: '', keyFile: ''
  }), /TLS_CERT_FILE/);
});

test('separate relay sockets route only paired binary chunks and preserve the main signal connection', async (t) => {
  const { join, base } = await fixture(t, { tcpRelay: true });
  assert.equal((await (await fetch(base + '/api/info')).json()).tcpRelay, true);
  const url = base.replace('http:', 'ws:') + '/relay';
  const host = await join(), ctrl = await join();
  await register(host);
  ctrl.send(dial);
  const accepted = await ctrl.expect('connect-accepted');
  const incoming = await host.expect('incoming-session');
  assert.equal((await openRelay(url, 'b'.repeat(64)).next()).closed, 1008);
  const [left, right] = await startRelay(url, host, ctrl, accepted, incoming);
  assert.equal((await openRelay(url, accepted.tcpRelayTicket).next()).closed, 1008);

  const sample = crypto.randomBytes(65536);
  for (let i = 0; i < 20; i++) left.socket.send(sample);
  for (let i = 0; i < 20; i++) assert.deepEqual(await right.next(), sample);
  right.socket.send(Buffer.from([0]));
  assert.deepEqual(await left.next(), Buffer.from([0]));
  left.socket.send(Buffer.alloc(65537));
  assert.equal((await left.next()).closed, 1009);
  assert.equal((await right.next()).closed, 1000);

  ctrl.send({ type: 'ping', ts: 91 });
  assert.equal((await ctrl.expect('pong')).ts, 91);
  ctrl.send({ type: 'end-session', sessionId: accepted.sessionId });
  await host.expect('session-ended');
  ctrl.send(dial);
  const next = await ctrl.expect('connect-accepted');
  const current = await host.expect('incoming-session');
  const waiting = openRelay(url, next.tcpRelayTicket);
  await new Promise((resolve) => waiting.socket.addEventListener('open', resolve));
  host.send({ type: 'end-session', sessionId: current.sessionId });
  await ctrl.expect('session-ended');
  assert.ok((await waiting.next()).closed);
  assert.equal((await openRelay(url, current.tcpRelayTicket).next()).closed, 1008);
});

test('handoff clears relay access and reissues independent session tickets', async (t) => {
  const { join, base } = await fixture(t, { tcpRelay: true });
  const url = base.replace('http:', 'ws:') + '/relay';
  const host = await join(), ctrl = await join(), next = await join();
  await register(host);
  ctrl.send(dial);
  const accepted = await ctrl.expect('connect-accepted');
  const incoming = await host.expect('incoming-session');
  const [one, two] = await startRelay(url, host, ctrl, accepted, incoming);
  ctrl.send({ type: 'relay-create-baton', sessionId: accepted.sessionId });
  const { batonCode } = await ctrl.expect('relay-baton-created');
  next.send({ type: 'relay-accept', transport, batonCode });
  assert.equal((await one.next()).closed, 1000);
  assert.equal((await two.next()).closed, 1000);
  const current = await next.expect('connect-accepted');
  assert.notEqual(current.tcpRelayTicket, accepted.tcpRelayTicket);
  await host.expect('session-ended');
  const [left, right] = await startRelay(url, host, next, current, await host.expect('incoming-session'));
  host.close();
  assert.equal((await left.next()).closed, 1000);
  assert.equal((await right.next()).closed, 1000);
  await next.expect('session-ended');
});

test('WSS with explicit local test CA, STUN and TCP relay', async (t) => {
  const fs = require('node:fs');
  const os = require('node:os');
  const path = require('node:path');
  const { execFile, execFileSync } = require('node:child_process');
  const { promisify } = require('node:util');
  const gitOpenSSL = path.join(process.env.ProgramFiles || 'C:/Program Files', 'Git/mingw64/bin/openssl.exe');
  const openssl = fs.existsSync(gitOpenSSL) ? gitOpenSSL : 'openssl';
  try { execFileSync(openssl, ['version'], { windowsHide: true }); }
  catch { return t.skip('Install OpenSSL to run the WSS test'); }

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wt-wss-'));
  const certFile = path.join(tmpDir, 'cert.pem');
  const keyFile = path.join(tmpDir, 'key.pem');
  t.after(() => {
    for (const file of [certFile, keyFile]) fs.rmSync(file, { force: true });
    fs.rmdirSync(tmpDir);
  });
  execFileSync(openssl, [
    'req', '-new', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1',
    '-subj', '/CN=localhost', '-addext', 'subjectAltName=IP:127.0.0.1',
    '-keyout', keyFile, '-out', certFile
  ], { windowsHide: true, stdio: 'pipe' });
  const { base } = await fixture(t, {
    certFile, keyFile, turnHost: '', turnSecret: '', stunUrl: 'stun:example.test:3478', tcpRelay: true
  });

  // The throwaway certificate is trusted only in this child process.
  const script = `
    const assert = require('node:assert/strict');
    const token = process.env.SIGNAL_TEST_TOKEN;
    const transport = 'rtc-v1';
    const url = process.env.SIGNAL_TEST_URL;
    ${connect}
    ${register}
    ${startRelay}
    ${openRelay}
    (async () => {
      const host = await connect(url);
      await register(host);
      const ctrl = await connect(url);
      ctrl.send(${JSON.stringify(dial)});
      const accepted = await ctrl.expect('connect-accepted');
      assert.deepEqual(accepted.rtcIceServers, ['stun:example.test:3478']);
      const incoming = await host.expect('incoming-session');
      const [first, second] = await startRelay(url.slice(0, -3) + '/relay', host, ctrl, accepted, incoming);
      first.socket.send(Buffer.from([1,2,3]));
      assert.deepEqual(await second.next(), Buffer.from([1,2,3]));
      first.socket.close();
      assert.equal((await second.next()).closed, 1000);
      host.close();
      ctrl.close();
    })().catch(err => { console.error(err); process.exit(1); });
  `;
  await promisify(execFile)(process.execPath, ['-e', script], {
    windowsHide: true, timeout: 10000,
    env: {
      ...process.env, NODE_EXTRA_CA_CERTS: certFile, SIGNAL_TEST_TOKEN: token,
      SIGNAL_TEST_URL: base.replace('http:', 'wss:') + '/ws'
    }
  });
});
