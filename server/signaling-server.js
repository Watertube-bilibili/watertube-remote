'use strict';

const http = require('node:http');
const https = require('node:https');
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const { TinyWebSocketServer } = require('./tiny-ws');
const { configureIce } = require('./ice-servers');
const { version } = require('../package.json');

const NATIVE_RTC = 'rtc-v1';
const BATON_TTL = 5 * 60 * 1000;
const WEB_TYPES = {
  '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8', '.svg': 'image/svg+xml',
  '.png': 'image/png', '.ico': 'image/x-icon', '.json': 'application/json',
  '.webmanifest': 'application/manifest+json', '.webp': 'image/webp', '.ttf': 'font/ttf'
};

function handleHttp(req, res, publicDir, tokenRequired, tcpRelay) {
  res.setHeader('Cache-Control', 'no-store');
  res.setHeader('X-Content-Type-Options', 'nosniff');
  res.setHeader('Referrer-Policy', 'no-referrer');
  const fail = (status) => { res.writeHead(status); res.end(); };
  if (!['GET', 'HEAD'].includes(req.method)) return fail(405);
  let urlPath;
  try { urlPath = decodeURIComponent(new URL(req.url, 'http://localhost').pathname); }
  catch { return fail(400); }
  if (urlPath === '/api/info') {
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({
      ok: true, app: 'WaterTube Remote', version, tokenRequired, tcpRelay,
      hostname: '浏览器', isLoopbackCaller: false, lanUrls: [], transports: [NATIVE_RTC]
    }));
    return;
  }

  // The server has no OS or management bridge, even when a reverse proxy
  // makes every request appear to be from localhost.
  if (urlPath.startsWith('/api/') || !publicDir) return fail(404);
  const name = urlPath === '/' ? 'index.html' : urlPath.slice(1);
  const mime = name === 'fonts/LICENSE.txt' ? 'text/plain; charset=utf-8' : WEB_TYPES[path.extname(name).toLowerCase()];
  if (!mime || !/^[a-z0-9_./-]+$/i.test(name)) return fail(404);
  fs.realpath(path.resolve(publicDir, name), (err, file) => {
    if (err || !file.startsWith(publicDir + path.sep)) return fail(404);
    const stream = fs.createReadStream(file);
    stream.on('error', () => res.headersSent ? res.destroy() : fail(404));
    stream.once('open', () => {
      if (mime === 'font/ttf') res.setHeader('Cache-Control', 'public, max-age=86400');
      res.writeHead(200, { 'Content-Type': mime });
      stream.pipe(res);
    });
  });
}

function deviceNumber(value) {
  const id = typeof value === 'string' ? value.replace(/\s/g, '') : '';
  return /^\d{9}$/.test(id) ? id : '';
}

function label(value, fallback = '') {
  return typeof value === 'string' && value ? value.replace(/[\x00-\x1f\x7f]/g, '').slice(0, 80) : fallback;
}

function screens(list) {
  if (!Array.isArray(list)) return [];
  return list.slice(0, 16).filter((s) => s && Number.isInteger(s.width) && Number.isInteger(s.height))
    .map(({ index, primary, x, y, width, height }, i) => ({
      index: Number.isInteger(index) ? index : i, primary: primary === true,
      x: Number.isInteger(x) ? x : 0, y: Number.isInteger(y) ? y : 0, width, height
    }));
}

function send(peer, message) {
  if (peer?.ws.readyState === 1) peer.ws.send(JSON.stringify(message));
}

function batonCode() {
  const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  return Array.from(crypto.randomBytes(6), (b) => alphabet[b % alphabet.length]).join('');
}

function peerName(peer) {
  return { peerId: peer.id, hostname: peer.hostname, deviceId: peer.deviceId || peer.claimedId };
}

// A relay pairs exactly two dedicated sockets. The server never interprets
// the inner TLS stream. No credential is sent in the HTTP request target.
function createTcpRelay() {
  const tickets = new Map();
  const lifetime = 120000;

  function issue() {
    const controllerTicket = crypto.randomBytes(32).toString('hex');
    const hostTicket = crypto.randomBytes(32).toString('hex');
    const participants = [null, null];
    const expires = Date.now() + lifetime;
    let closed = false, ready = false, requested = false, approved = false;
    const timer = setTimeout(() => close(1008), lifetime);
    timer.unref();

    function close(code = 1000) {
      if (closed) return;
      closed = true;
      clearTimeout(timer);
      tickets.delete(hostTicket);
      tickets.delete(controllerTicket);
      for (const ws of participants) {
        ws?.socket.resume();
        ws?.close(code);
      }
      participants.fill(null);
    }

    function start() {
      if (closed || ready || !approved || !participants.every(Boolean)) return;
      ready = true;
      clearTimeout(timer);
      for (const ws of participants) {
        ws.allowBinary = true;
        ws.maxMessageBytes = 65536;
        ws.socket.setTimeout(120000, () => close(1001));
        ws.send(JSON.stringify({ type: 'relay-ready' }));
      }
    }

    function attach(index, ws) {
      if (closed || Date.now() >= expires) return ws.close(1008);
      participants[index] = ws;
      ws.once('close', () => close());
      let paused = false;
      ws.on('message', (data, binary) => {
        if (!binary || !ready || !data.length) return close(1008);
        const other = participants[1 - index];
        if (!other || other.socket.writableLength > 512 * 1024) return close(1009);
        // Forward whole binary messages in order. Pausing this side applies
        // TCP backpressure to the sender instead of queuing frames in JS.
        if (!other.send(data) && !paused) {
          paused = true;
          ws.socket.pause();
          other.socket.once('drain', () => {
            paused = false;
            if (!closed) ws.socket.resume();
          });
        }
      });
      start();
    }

    tickets.set(controllerTicket, (ws) => attach(0, ws));
    tickets.set(hostTicket, (ws) => attach(1, ws));
    return {
      controllerTicket, hostTicket, close,
      get active() { return ready; },
      negotiate(fromController, { type, fingerprint }) {
        if (closed || approved || Date.now() >= expires) return;
        if (type === 'tcp-fallback' && fromController && !requested) {
          requested = true;
          return { type };
        }
        if (type === 'tcp-ready' && !fromController && requested &&
            typeof fingerprint === 'string' && /^[a-f0-9]{64}$/.test(fingerprint)) {
          approved = true;
          start();
          return { type, fingerprint };
        }
      }
    };
  }

  function authorize(ws, url) {
    if (url.search) return ws.close(1008);
    ws.maxMessageBytes = 512;
    const timer = setTimeout(() => ws.close(1008), 10000);
    timer.unref();
    ws.once('close', () => clearTimeout(timer));
    ws.once('message', (raw) => {
      clearTimeout(timer);
      let auth;
      try { auth = JSON.parse(raw); } catch { return ws.close(1008); }
      const attach = auth?.type === 'relay-auth' && tickets.get(auth.ticket);
      if (!attach) return ws.close(1008);
      tickets.delete(auth.ticket);
      attach(ws);
    });
  }

  return { issue, authorize, lifetime };
}

// rtc-v1 uses flat strings. The older browser WebRTC protocol nests
// RTCSessionDescription and RTCIceCandidate objects instead.
function validatedSignal(session, fromController, payload) {
  if (!payload) return;
  const { type, sdp, candidate, mid } = payload;
  const native = session.transport === NATIVE_RTC;
  if (native && (type === 'tcp-fallback' || type === 'tcp-ready')) {
    return session.relay?.negotiate(fromController, payload);
  }
  if (type === 'offer' || type === 'answer') {
    if (fromController !== (type === 'offer')) return;
    const text = native ? sdp : sdp?.sdp;
    if (typeof text !== 'string' || text.length > 65536 || !/^v=0(\r?\n|$)/.test(text)) return;
    if (!native && sdp.type && sdp.type !== type) return;
    if (native) {
      if (type === 'offer' ? session.offered : !session.offered || session.answered) return;
      if (type === 'offer') session.offered = true;
      else session.answered = true;
    }
    return { type, sdp: native ? text : { type, sdp: text } };
  }
  if (type !== (native ? 'candidate' : 'ice')) return;
  const text = native ? candidate : candidate?.candidate;
  if (typeof text !== 'string' || !/^(?:a=)?candidate:[^\r\n\0]{1,2048}$/.test(text)) return;
  if (native) {
    if (typeof mid !== 'string' || !/^[a-z0-9_.-]{0,64}$/i.test(mid)) return;
    if (++session.candidateCount > 256) return;
    return { type, candidate: text, mid };
  }
  const { sdpMid, sdpMLineIndex, usernameFragment } = candidate;
  if (sdpMid != null && typeof sdpMid !== 'string') return;
  if (sdpMLineIndex != null && !Number.isInteger(sdpMLineIndex)) return;
  if (usernameFragment != null && typeof usernameFragment !== 'string') return;
  return { type, candidate: { candidate: text, sdpMid, sdpMLineIndex, usernameFragment } };
}

function createSignalingServer(options = {}) {
  const publicRoot = options.publicDir || path.resolve(options.rootDir || path.join(__dirname, '..'), 'public');
  const publicDir = options.publicDir !== false && fs.existsSync(publicRoot) ? fs.realpathSync(publicRoot) : null;
  const port = Number(options.port ?? process.env.PORT ?? 8787);
  const bind = options.bindHost ?? process.env.BIND_HOST ?? '127.0.0.1';
  const requiredToken = String(options.token ?? process.env.SIGNAL_TOKEN ?? '');
  const legacyFrames = options.allowLegacyFrames ?? (process.env.ALLOW_LEGACY_FRAMES === '1');
  const isLocal = ['127.0.0.1', '::1'].includes(bind);
  if (!isLocal && requiredToken.trim().length < 16) {
    throw new Error('A non-loopback listener requires SIGNAL_TOKEN of at least 16 characters');
  }
  const issueIce = configureIce(options, Boolean(requiredToken));
  const pepper = crypto.randomBytes(32);
  const digest = (key) => crypto.createHmac('sha256', pepper).update(key).digest();
  const tokenHash = digest(requiredToken);
  const authenticated = (value) => !requiredToken ||
    (typeof value === 'string' && crypto.timingSafeEqual(tokenHash, digest(value)));
  const hashPin = (value) => typeof value === 'string' && value.length && value.length <= 256 ? digest(value) : null;

  const hosts = new Map(); // device number -> registered connection
  const peers = new Set();
  const sessions = new Map();
  const batons = new Map();
  const certFile = options.certFile ?? process.env.TLS_CERT_FILE;
  const keyFile = options.keyFile ?? process.env.TLS_KEY_FILE;
  if (!!certFile !== !!keyFile) throw new Error('Set both TLS_CERT_FILE and TLS_KEY_FILE');
  const tcpRelay = options.tcpRelay ?? (process.env.TCP_RELAY === '1');
  if (tcpRelay && !requiredToken.trim()) throw new Error('TCP_RELAY requires SIGNAL_TOKEN');
  if (tcpRelay && !certFile && !isLocal) throw new Error('Public TCP_RELAY requires TLS_CERT_FILE and TLS_KEY_FILE');
  const relay = tcpRelay ? createTcpRelay() : null;
  const handler = (req, res) => handleHttp(req, res, publicDir, !!requiredToken, !!relay);
  const server = certFile
    ? https.createServer({ cert: fs.readFileSync(certFile), key: fs.readFileSync(keyFile), minVersion: 'TLSv1.2' }, handler)
    : http.createServer(handler);
  server.maxConnections = 512;
  const wss = new TinyWebSocketServer(server, relay ? ['/ws', '/relay'] : '/ws', (req) => {
    if (requiredToken) return true;
    // A local server without a token must not accept arbitrary browser origins.
    if (!/^(localhost|127\.0\.0\.1|\[::1\])(:\d+)?$/i.test(req.headers.host)) return false;
    if (!req.headers.origin) return true;
    try { return new URL(req.headers.origin).host === req.headers.host; }
    catch { return false; }
  });

  function listPeers(recipient) {
    const list = Array.from(hosts.values(), (p) => ({
      deviceId: p.deviceId, hostname: p.hostname, monitors: p.monitors, clientType: p.clientType,
      transport: p.transport, allowRelay: p.allowRelay, pinOptional: p.pinOptional, online: true
    }));
    const msg = { type: 'peers-list', peers: list };
    if (recipient) return send(recipient, msg);
    for (const p of peers) if (p.authenticated) send(p, msg);
  }

  function register(peer, msg) {
    const id = deviceNumber(msg.deviceId);
    if (!id || (msg.transport != null && msg.transport !== NATIVE_RTC)) {
      return send(peer, { type: 'error', error: '设备码或传输协议无效' });
    }
    if (hosts.has(id) && hosts.get(id) !== peer) {
      return send(peer, { type: 'error', error: '此设备码已在线，请检查是否重复启动客户端' });
    }
    if (peer.deviceId && (id !== peer.deviceId || peer.transport !== msg.transport)) {
      return send(peer, { type: 'error', error: '变更设备码或传输协议需要重新连接' });
    }
    if (msg.transport !== NATIVE_RTC && msg.clientType === 'native-win32' && !legacyFrames) {
      return send(peer, { type: 'error', error: '请更新 Windows 客户端，使用 WebRTC 直连' });
    }
    peer.deviceId = id;
    peer.hostname = label(msg.hostname, '电脑');
    peer.transport = msg.transport;
    peer.clientType = msg.transport === NATIVE_RTC || msg.clientType === 'native-win32' ? 'native-win32' : 'web';
    peer.passcode = hashPin(msg.passcode);
    peer.unattended = hashPin(msg.unattended);
    // Only the new native host asks for separate local approval on every
    // session. Legacy clients must always supply a matching PIN.
    peer.pinOptional = peer.transport === NATIVE_RTC && msg.pinOptional === true;
    peer.monitors = screens(msg.monitors);
    peer.allowRelay = msg.allowRelay === true;
    if (legacyFrames && !peer.transport) peer.ws.maxMessageBytes = 4 * 1024 * 1024;
    hosts.set(id, peer);
    send(peer, { type: 'host-registered', deviceId: id, transport: msg.transport });
    listPeers();
  }

  function removeSession(session) {
    sessions.delete(session.id);
    batons.delete(session.baton);
    session.host.activeSession = null;
    clearTimeout(session.timeout);
    session.relay?.close();
  }

  function beginSession(host, controller, mode, previous) {
    const id = crypto.randomBytes(16).toString('hex');
    const priorChain = previous?.chain || [];
    const chain = [...priorChain, { ...peerName(controller), hop: priorChain.length + 1, ts: Date.now() }];
    const session = { id, host, controller, mode, chain, transport: host.transport, candidateCount: 0 };
    host.activeSession = id;
    sessions.set(id, session);
    const rtc = session.transport === NATIVE_RTC;
    if (rtc) {
      session.relay = relay?.issue();
      session.timeout = setTimeout(() => {
        if (session.answered || session.relay?.active) return;
        removeSession(session);
        for (const p of [host, controller]) send(p, { type: 'session-ended', sessionId: id });
      }, relay?.lifetime || 90000);
      session.timeout.unref();
    }
    const common = {
      sessionId: id, mode, transport: session.transport,
      isRelayHandoff: !!previous, relayChain: chain, allowRelay: host.allowRelay
    };
    send(controller, {
      tcpRelayTicket: session.relay?.controllerTicket,
      ...common, type: 'connect-accepted', targetId: host.deviceId, hostPeerId: host.id, hostname: host.hostname,
      monitors: host.monitors, clientType: host.clientType, rtcIceServers: rtc ? issueIce() : undefined
    });
    send(host, {
      tcpRelayTicket: session.relay?.hostTicket,
      ...common, type: 'incoming-session', ctrlPeerId: controller.id, ctrlHostname: controller.hostname,
      ctrlDeviceId: peerName(controller).deviceId, isLoopbackPair: false, rtcIceServers: rtc ? issueIce() : undefined
    });
  }

  function authenticateSession(controller, msg) {
    const targetId = deviceNumber(msg.targetId);
    const host = hosts.get(targetId);
    const reject = (reason) => send(controller, { type: 'connect-rejected', targetId, reason });
    if (!host) return reject('目标设备不在线或未开启共享');
    if (host === controller) return reject('无法连接本机');
    if (host.transport !== msg.transport || (controller.deviceId && controller.transport !== host.transport)) {
      return reject('两端传输协议不同，请使用相同版本的桌面客户端');
    }
    const missing = msg.passcode == null || msg.passcode === '';
    if (missing && !host.pinOptional) return reject('目标设备需要连接密码');
    if (!missing && host.blockUntil > Date.now()) return reject('密码错误次数过多，请稍后重试');
    const pin = hashPin(msg.passcode);
    const matches = (value) => value && pin && crypto.timingSafeEqual(pin, value);
    if (!missing && ![host.passcode, host.unattended].some(matches)) {
      if (++host.failures >= 5) {
        host.blockUntil = Date.now() + 60000;
        host.failures = 0;
      }
      return reject('连接密码错误');
    }
    if (!missing) host.failures = 0;
    if (host.activeSession) return reject('目标设备正在会话中');
    if (!controller.deviceId) {
      controller.claimedId = deviceNumber(msg.ctrlDeviceId);
      controller.hostname = label(msg.ctrlHostname, '控制端');
    }
    beginSession(host, controller, ['desktop', 'file', 'terminal'].includes(msg.mode) ? msg.mode : 'desktop');
  }

  function invite(peer, msg) {
    const session = sessions.get(msg.sessionId);
    const fail = (error) => send(peer, { type: 'relay-error', error });
    if (!session || peer !== session.controller) return fail('仅当前主控方可以发起接力');
    if (!session.host.allowRelay) return fail('被控端未开启接力权限');
    const target = msg.type === 'relay-handoff' ? hosts.get(deviceNumber(msg.targetDeviceId)) : null;
    if (target === undefined) return fail('目标设备未在线');
    if (target && (target === peer || target === session.host || target.transport !== session.transport)) {
      return fail('请选择其他使用相同协议的接力设备');
    }
    if (session.chain.length >= 32) return fail('接力次数已达上限，请重新连接');
    batons.delete(session.baton);
    let code;
    do { code = batonCode(); } while (batons.has(code));
    session.baton = code;
    batons.set(code, { session, target, expiresAt: Date.now() + BATON_TTL });
    const info = {
      batonCode: code, hostDeviceId: session.host.deviceId, hostHostname: session.host.hostname,
      relayChain: session.chain, expiresInSec: BATON_TTL / 1000
    };
    if (target) {
      send(target, {
        type: 'relay-offer', ...info, fromDeviceId: peerName(peer).deviceId,
        fromHostname: peer.hostname, nextHop: session.chain.length + 1, note: label(msg.note)
      });
      send(peer, { type: 'relay-sent', batonCode: code, targetDeviceId: target.deviceId });
    } else {
      send(peer, { type: 'relay-baton-created', ...info });
    }
  }

  function claim(peer, msg) {
    const code = label(msg.batonCode).trim().toUpperCase();
    const baton = batons.get(code);
    const fail = (error) => send(peer, { type: 'relay-error', error });
    if (!baton || baton.expiresAt <= Date.now() || (baton.target && peer !== baton.target)) {
      return fail('接力码无效或已过期');
    }
    const { session } = baton;
    const { host, controller, transport } = session;
    if (msg.type === 'relay-decline') {
      if (baton.target !== peer) return;
      batons.delete(code);
      return send(controller, { type: 'relay-declined', batonCode: code, byHostname: peer.hostname });
    }
    if (!host.allowRelay || peer === host || peer === controller) return fail('无法交接此会话');
    if (msg.transport !== transport || (peer.deviceId && peer.transport !== transport)) {
      return fail('两端传输协议不同，请使用相同版本的桌面客户端');
    }
    if (!peer.deviceId) {
      peer.claimedId = deviceNumber(msg.deviceId);
      peer.hostname = label(msg.hostname, '接棒控制端');
    }
    removeSession(session);
    if (transport === NATIVE_RTC) send(host, { type: 'session-ended', sessionId: session.id });
    beginSession(host, peer, session.mode, session);
    send(controller, {
      type: 'relay-handed-off', sessionId: session.id, nextSessionId: host.activeSession,
      nextDeviceId: peerName(peer).deviceId, nextHostname: peer.hostname,
      relayChain: sessions.get(host.activeSession).chain
    });
  }

  function route(peer, msg) {
    const session = sessions.get(msg.sessionId);
    if (!session || (session.controller !== peer && session.host !== peer)) return;
    const fromController = session.controller === peer;
    const other = fromController ? session.host : session.controller;
    if (msg.type === 'end-session') {
      removeSession(session);
      send(other, { type: 'session-ended', sessionId: session.id });
      return;
    }
    let payload;
    if (msg.type === 'signal') {
      payload = validatedSignal(session, fromController, msg.payload);
      if (!payload) return;
    } else {
      // Explicit opt-in for pre-WebRTC Windows hosts only. Never use this path
      // as a fallback when rtc-v1 ICE negotiation fails.
      if (!legacyFrames || session.transport || session.host.clientType !== 'native-win32') return;
      if (msg.type === 'native-input' && !fromController) return;
      if ((msg.type === 'native-frame' || msg.type === 'native-meta') && fromController) return;
      if (!msg.payload || typeof msg.payload !== 'object' || Array.isArray(msg.payload)) return;
      payload = msg.payload;
    }
    send(other, { type: msg.type, sessionId: session.id, fromPeerId: peer.id, payload });
  }

  function receive(peer, raw) {
    let msg;
    try { msg = JSON.parse(raw); } catch { return; }
    if (typeof msg?.type !== 'string') return;
    if (msg.type === 'auth') {
      if (!authenticated(msg.token)) {
        send(peer, { type: 'auth-error', error: '信令令牌无效' });
        if (++peer.authFailures >= 3) peer.ws.close(1008);
        return;
      }
      peer.authenticated = true;
      return send(peer, { type: 'auth-ok' });
    }
    if (!peer.authenticated) return send(peer, { type: 'error', error: '需要信令令牌' });
    switch (msg.type) {
      case 'ping':
        return send(peer, { type: 'pong', ts: Number.isFinite(msg.ts) ? msg.ts : Date.now() });
      case 'register-host':
        return register(peer, msg);
      case 'update-host':
        if (hosts.get(peer.deviceId) !== peer) return;
        if (msg.passcode !== undefined) peer.passcode = hashPin(msg.passcode);
        if (msg.unattended !== undefined) peer.unattended = hashPin(msg.unattended);
        if (msg.pinOptional !== undefined) {
          peer.pinOptional = peer.transport === NATIVE_RTC && msg.pinOptional === true;
        }
        if (msg.monitors !== undefined) peer.monitors = screens(msg.monitors);
        if (msg.allowRelay !== undefined) {
          peer.allowRelay = msg.allowRelay === true;
          if (!peer.allowRelay) batons.delete(sessions.get(peer.activeSession)?.baton);
        }
        return listPeers();
      case 'list-peers':
        return listPeers(peer);
      case 'connect-request':
        return authenticateSession(peer, msg);
      case 'relay-handoff':
      case 'relay-create-baton':
        return invite(peer, msg);
      case 'relay-accept':
      case 'relay-decline':
        return claim(peer, msg);
      case 'signal':
      case 'end-session':
      case 'native-frame':
      case 'native-input':
      case 'native-meta':
      case 'native-bulk':
        return route(peer, msg);
    }
  }

  wss.on('connection', (ws, req, url) => {
    if (url.pathname === '/relay') return relay.authorize(ws, url);
    const peer = {
      id: crypto.randomBytes(16).toString('hex'), ws,
      authenticated: authenticated(url.searchParams.get('token')),
      deviceId: '', claimedId: '', hostname: '控制端', failures: 0, authFailures: 0, alive: true
    };
    peers.add(peer);
    send(peer, {
      type: 'welcome', peerId: peer.id, authenticated: peer.authenticated,
      tokenRequired: !!requiredToken, tcpRelay: !!relay, transports: [NATIVE_RTC]
    });
    const authTimeout = setTimeout(() => { if (!peer.authenticated) ws.close(1008); }, 15000);
    authTimeout.unref();
    ws.on('message', (raw) => receive(peer, raw));
    ws.on('pong', () => { peer.alive = true; });
    ws.on('close', () => {
      clearTimeout(authTimeout);
      peers.delete(peer);
      if (hosts.get(peer.deviceId) === peer) {
        hosts.delete(peer.deviceId);
        listPeers();
      }
      for (const [code, invitation] of batons) {
        if (invitation.target === peer) batons.delete(code);
      }
      for (const session of sessions.values()) {
        if (peer === session.host || peer === session.controller) {
          route(peer, { type: 'end-session', sessionId: session.id });
        }
      }
    });
  });

  let heartbeat;
  function listen(startPort, allowIncrement) {
    return new Promise((resolve, reject) => {
      const onError = (err) => {
        server.removeListener('listening', onListening);
        if (allowIncrement && err.code === 'EADDRINUSE' && startPort < port + 20) {
          resolve(listen(startPort + 1, true));
        } else reject(err);
      };
      const onListening = () => {
        server.removeListener('error', onError);
        heartbeat = setInterval(() => {
          for (const p of peers) {
            if (!p.alive) p.ws.close(1001);
            else { p.alive = false; p.ws.ping(); }
          }
        }, 25000);
        heartbeat.unref();
        resolve({ port: server.address().port, bind, lanUrls: [] });
      };
      server.once('error', onError).once('listening', onListening);
      server.listen(startPort, bind);
    });
  }

  return {
    server, wss,
    start: (allowIncrement = false) => listen(port, allowIncrement),
    async stop() {
      clearInterval(heartbeat);
      wss.closeAll();
      await new Promise((resolve) => server.close(resolve));
    }
  };
}

if (require.main === module) {
  const srv = createSignalingServer();
  srv.start().then(({ bind, port }) => {
    const scheme = process.env.TLS_CERT_FILE ? 'wss://' : 'ws://';
    console.log('[WaterTube] Signaling listening on ' + scheme + bind + ':' + port + '/ws');
    if (!process.env.SIGNAL_TOKEN) console.warn('Local use only. Set SIGNAL_TOKEN before proxying to this server.');
  });
}

module.exports = { createSignalingServer };
