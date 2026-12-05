const http = require('http');
const fs = require('fs');
const os = require('os');
const path = require('path');
const crypto = require('crypto');
const { TinyWebSocketServer } = require('./tiny-ws');
const { HostBridge, sendWolPacket, getLanIpv4List, getLocalMacAddress } = require('./host-bridge');
const { AutoUpdater, readPackageVersion } = require('./updater');

const BATON_ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const BATON_TTL_MS = 5 * 60 * 1000;

function generateBatonCode(len = 6) {
  let out = '';
  const bytes = crypto.randomBytes(len);
  for (let i = 0; i < len; i++) {
    out += BATON_ALPHABET[bytes[i] % BATON_ALPHABET.length];
  }
  return out;
}

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.json': 'application/json; charset=utf-8',
  '.webmanifest': 'application/manifest+json; charset=utf-8',
  '.webp': 'image/webp'
};

function isLoopbackAddress(addr) {
  if (!addr) return false;
  return addr === '127.0.0.1' || addr === '::1' || addr === '::ffff:127.0.0.1';
}

function readJsonBody(req) {
  return new Promise((resolve, reject) => {
    let raw = '';
    req.on('data', (chunk) => {
      raw += chunk;
      if (raw.length > 2 * 1024 * 1024) {
        reject(new Error('Body too large'));
      }
    });
    req.on('end', () => {
      if (!raw) return resolve({});
      try { resolve(JSON.parse(raw)); }
      catch (e) { reject(e); }
    });
    req.on('error', reject);
  });
}

function createSignalingServer(options = {}) {
  const rootDir = options.rootDir || path.resolve(__dirname, '..');
  const publicDir = options.publicDir || path.join(rootDir, 'public');
  const preferredPort = Number(options.port ?? process.env.PORT ?? 8787);
  const requiredToken = String(options.token ?? process.env.SIGNAL_TOKEN ?? '');
  const hostBridge = options.hostBridge || new HostBridge({ rootDir });
  const appVersion = readPackageVersion(rootDir);
  const updater = options.updater || new AutoUpdater({
    rootDir,
    currentVersion: appVersion,
    feedUrl: options.updateFeedUrl,
    onExit: () => {
      try { hostBridge.dispose(); } catch {}
    }
  });

  // Signaling registries
  const hosts = new Map();       // deviceId -> { deviceId, passcode, unattended, hostname, monitors, mac, allowRelay, ws, peerId }
  const peers = new Map();       // peerId -> { peerId, ws, isLoopback, authenticated, deviceId, hostname }
  const sessions = new Map();    // sessionId -> { sessionId, hostPeerId, hostDeviceId, hostHostname, hostMonitors, ctrlPeerId, ctrlDeviceId, ctrlHostname, mode, relayChain }
  const batons = new Map();      // batonCode -> { batonCode, sessionId, fromPeerId, fromDeviceId, fromHostname, targetDeviceId, hostPeerId, hostDeviceId, hostHostname, hostMonitors, mode, relayChain, note, expiresAt }

  const server = http.createServer(async (req, res) => {
    const reqUrl = new URL(req.url || '/', `http://${req.headers.host || '127.0.0.1'}`);
    const pathname = decodeURIComponent(reqUrl.pathname);

    if (pathname === '/api/info' && req.method === 'GET') {
      const addr = server.address();
      const activePort = addr && typeof addr === 'object' ? addr.port : preferredPort;
      const lanUrls = getLanIpv4List().map((ip) => `http://${ip}:${activePort}`);
      res.writeHead(200, {
        'Content-Type': 'application/json; charset=utf-8',
        'Cache-Control': 'no-store',
        'Access-Control-Allow-Origin': '*'
      });
      res.end(
        JSON.stringify({
          ok: true,
          app: 'WaterTube Remote',
          version: appVersion,
          hostname: os.hostname(),
          mac: getLocalMacAddress(),
          port: activePort,
          tokenRequired: Boolean(requiredToken),
          lanUrls,
          isLoopbackCaller: isLoopbackAddress(req.socket.remoteAddress),
          onlineHosts: hosts.size
        })
      );
      return;
    }

    if (pathname === '/api/turn-credentials' && req.method === 'GET') {
      const cfId = process.env.CF_TURN_TOKEN_ID || '';
      const cfTok = process.env.CF_TURN_API_TOKEN || '';
      res.writeHead(200, {
        'Content-Type': 'application/json; charset=utf-8',
        'Cache-Control': 'no-store',
        'Access-Control-Allow-Origin': '*'
      });
      if (!cfId || !cfTok) {
        res.end(JSON.stringify({ ok: true, provider: 'none', iceServers: [] }));
        return;
      }
      try {
        const cfRes = await fetch(`https://rtc.live.cloudflare.com/v1/turn/keys/${cfId}/credentials/generate-ice-servers`, {
          method: 'POST',
          headers: {
            'Authorization': `Bearer ${cfTok}`,
            'Content-Type': 'application/json'
          },
          body: JSON.stringify({ ttl: 3600 })
        });
        const data = await cfRes.json();
        const rawList = Array.isArray(data.iceServers) ? data.iceServers : data.iceServers ? [data.iceServers] : [];
        res.end(JSON.stringify({ ok: true, provider: 'cloudflare', iceServers: rawList }));
      } catch (err) {
        res.end(JSON.stringify({ ok: false, error: err.message, iceServers: [] }));
      }
      return;
    }

    // Loopback-only Host OS Bridge endpoints
    if (pathname.startsWith('/api/host/')) {
      if (!isLoopbackAddress(req.socket.remoteAddress)) {
        res.writeHead(403, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: false, error: 'Host API restricted to loopback desktop client' }));
        return;
      }
      try {
        await handleHostHttp(pathname, req, res);
      } catch (err) {
        res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: false, error: err.message }));
      }
      return;
    }

    // Static public files (with fallback to root icon.svg)
    let relPath = pathname === '/' ? 'index.html' : pathname.replace(/^\/+/, '');
    let resolved = path.resolve(publicDir, relPath);
    if (relPath === 'icon.svg' && !fs.existsSync(resolved)) {
      const rootIcon = path.join(rootDir, 'icon.svg');
      if (fs.existsSync(rootIcon)) resolved = rootIcon;
    } else if (!resolved.startsWith(path.resolve(publicDir))) {
      res.writeHead(403);
      res.end('Forbidden');
      return;
    }

    if (!fs.existsSync(resolved) || fs.statSync(resolved).isDirectory()) {
      res.writeHead(404);
      res.end('Not Found');
      return;
    }

    const ext = path.extname(resolved).toLowerCase();
    res.writeHead(200, {
      'Content-Type': MIME_TYPES[ext] || 'application/octet-stream',
      'Cache-Control': 'no-store'
    });
    fs.createReadStream(resolved).pipe(res);
  });

  async function handleHostHttp(pathname, req, res) {
    const send = (obj, status = 200) => {
      res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' });
      res.end(JSON.stringify(obj));
    };

    if (pathname === '/api/host/state' && req.method === 'GET') {
      const monitors = await hostBridge.getMonitors();
      return send({
        ok: true,
        permissions: hostBridge.permissions,
        monitors,
        lanPeers: hostBridge.getLanPeers(),
        downloadDir: hostBridge.getDownloadDir()
      });
    }
    if (pathname === '/api/host/permissions' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send({ ok: true, permissions: hostBridge.setPermissions(body) });
    }
    if (pathname === '/api/host/command' && req.method === 'POST') {
      const body = await readJsonBody(req);
      if (body.type === 'privacy') return send(await hostBridge.setPrivacy(body.enable, body.monitor || 0));
      if (body.type === 'mute') return send(await hostBridge.setMute(body.enable));
      if (body.type === 'annotate') return send(await hostBridge.sendAnnotate(body));
      if (body.type === 'restore') {
        await hostBridge.restoreOnDisconnect();
        return send({ ok: true });
      }
      return send(await hostBridge.handleInputCommand(body));
    }
    if (pathname === '/api/host/wol' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const r = await sendWolPacket(body.mac, body.broadcastIp || '255.255.255.255', body.port || 9);
      return send(r);
    }
    if (pathname === '/api/host/files/list' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send({ ok: true, ...hostBridge.listDirectory(body.dir) });
    }
    if (pathname === '/api/host/files/save' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send(hostBridge.saveIncomingFileChunk(body));
    }
    if (pathname === '/api/host/files/read' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send({ ok: true, ...hostBridge.readFileBase64(body.path, body.offset || 0, body.length || 49152) });
    }
    if (pathname === '/api/host/lan-peers' && req.method === 'GET') {
      return send({ ok: true, peers: hostBridge.getLanPeers() });
    }
    if (pathname === '/api/host/update/status' && req.method === 'GET') {
      return send(updater.getStatus());
    }
    if (pathname === '/api/host/update/check' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send(await updater.checkForUpdate({ feedUrl: body.feedUrl }));
    }
    if (pathname === '/api/host/update/download' && req.method === 'POST') {
      return send(await updater.downloadUpdate());
    }
    if (pathname === '/api/host/update/prefs' && req.method === 'POST') {
      const body = await readJsonBody(req);
      return send(updater.setPrefs(body));
    }
    if (pathname === '/api/host/update/apply' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const hasActive = Boolean(body.activeSession) || sessions.size > 0;
      const result = updater.applyUpdate({
        activeSession: hasActive,
        allowExit: body.allowExit !== false
      });
      return send(result, result.ok ? 200 : 409);
    }
    return send({ ok: false, error: 'Unknown host endpoint' }, 404);
  }

  // WebSocket signaling & optional loopback bridge channel
  const wss = new TinyWebSocketServer(server, '/ws');

  function safeSend(ws, obj) {
    if (ws && ws.readyState === 1) {
      ws.send(JSON.stringify(obj));
    }
  }

  function broadcastPeersList() {
    const list = [];
    for (const h of hosts.values()) {
      list.push({
        deviceId: h.deviceId,
        hostname: h.hostname,
        monitors: h.monitors || [],
        mac: h.mac || '',
        clientType: h.clientType || 'web',
        allowRelay: h.allowRelay !== false,
        online: true
      });
    }
    for (const p of peers.values()) {
      if (p.authenticated) {
        safeSend(p.ws, { type: 'peers-list', peers: list });
      }
    }
  }

  function purgeBatonsForSession(sessionId) {
    for (const [code, b] of batons.entries()) {
      if (b.sessionId === sessionId || b.expiresAt <= Date.now()) {
        batons.delete(code);
      }
    }
  }

  function findOnlinePeerByDeviceId(deviceId) {
    const clean = String(deviceId || '').replace(/\s+/g, '');
    if (!clean) return null;
    const regHost = hosts.get(clean);
    if (regHost && peers.has(regHost.peerId)) return peers.get(regHost.peerId);
    for (const p of peers.values()) {
      if (p.authenticated && p.deviceId === clean) return p;
    }
    return null;
  }

  wss.on('connection', (ws, req, parsedUrl) => {
    const peerId = crypto.randomBytes(8).toString('hex');
    const urlToken = parsedUrl.searchParams.get('token') || '';
    const isLoopback = isLoopbackAddress(req.socket.remoteAddress);
    const initialAuth = !requiredToken || urlToken === requiredToken;

    const peer = {
      peerId,
      ws,
      isLoopback,
      authenticated: initialAuth,
      deviceId: null,
      hostname: os.hostname()
    };
    peers.set(peerId, peer);

    safeSend(ws, {
      type: 'welcome',
      peerId,
      authenticated: peer.authenticated,
      tokenRequired: Boolean(requiredToken)
    });

    ws.on('message', (raw) => {
      let msg;
      try { msg = JSON.parse(String(raw)); } catch { return; }

      if (msg.type === 'ping') {
        safeSend(ws, { type: 'pong', ts: msg.ts || Date.now() });
        return;
      }

      if (msg.type === 'auth') {
        if (!requiredToken || msg.token === requiredToken) {
          peer.authenticated = true;
          safeSend(ws, { type: 'auth-ok' });
          broadcastPeersList();
        } else {
          safeSend(ws, { type: 'auth-error', error: 'Invalid signaling token' });
        }
        return;
      }

      if (!peer.authenticated) {
        safeSend(ws, { type: 'error', error: 'Authentication required (token mismatch)' });
        return;
      }

      switch (msg.type) {
        case 'register-host': {
          const deviceId = String(msg.deviceId || '').replace(/\s+/g, '');
          if (!deviceId) return;
          if (peer.deviceId && hosts.get(peer.deviceId)?.peerId === peerId) {
            hosts.delete(peer.deviceId);
          }
          peer.deviceId = deviceId;
          peer.hostname = String(msg.hostname || os.hostname());
          hosts.set(deviceId, {
            deviceId,
            passcode: String(msg.passcode || ''),
            unattended: String(msg.unattended || ''),
            hostname: peer.hostname,
            monitors: Array.isArray(msg.monitors) ? msg.monitors : [],
            mac: String(msg.mac || ''),
            clientType: String(msg.clientType || 'web'),
            allowRelay: msg.allowRelay !== undefined ? Boolean(msg.allowRelay) : true,
            ws,
            peerId
          });
          if (peer.isLoopback) {
            const addr = server.address();
            hostBridge.startLanDiscovery({
              deviceId,
              hostname: msg.hostname || os.hostname(),
              port: addr && typeof addr === 'object' ? addr.port : preferredPort
            });
          }
          safeSend(ws, { type: 'host-registered', deviceId });
          broadcastPeersList();
          break;
        }

        case 'update-host': {
          if (!peer.deviceId || !hosts.has(peer.deviceId)) return;
          const h = hosts.get(peer.deviceId);
          if (msg.passcode !== undefined) h.passcode = String(msg.passcode);
          if (msg.unattended !== undefined) h.unattended = String(msg.unattended);
          if (msg.monitors !== undefined) h.monitors = msg.monitors;
          if (msg.allowRelay !== undefined) h.allowRelay = Boolean(msg.allowRelay);
          broadcastPeersList();
          break;
        }

        case 'list-peers': {
          const list = [];
          for (const h of hosts.values()) {
            list.push({
              deviceId: h.deviceId,
              hostname: h.hostname,
              monitors: h.monitors || [],
              mac: h.mac || '',
              clientType: h.clientType || 'web',
              allowRelay: h.allowRelay !== false,
              online: true
            });
          }
          safeSend(ws, { type: 'peers-list', peers: list });
          break;
        }

        case 'connect-request': {
          const targetId = String(msg.targetId || '').replace(/\s+/g, '');
          const passcode = String(msg.passcode || '');
          const hostEntry = hosts.get(targetId);
          if (!hostEntry) {
            safeSend(ws, { type: 'connect-rejected', targetId, reason: '目标设备不在线或未注册到当前信令服务器' });
            return;
          }
          const validPass =
            (hostEntry.passcode && hostEntry.passcode === passcode) ||
            (hostEntry.unattended && hostEntry.unattended === passcode);
          if (!validPass) {
            safeSend(ws, { type: 'connect-rejected', targetId, reason: '连接密码错误' });
            return;
          }
          if (msg.ctrlDeviceId && !peer.deviceId) {
            peer.deviceId = String(msg.ctrlDeviceId).replace(/\s+/g, '');
          }
          if (msg.ctrlHostname) {
            peer.hostname = String(msg.ctrlHostname);
          }
          const sessionId = crypto.randomBytes(8).toString('hex');
          const initialChain = [
            {
              peerId,
              deviceId: peer.deviceId || peerId.slice(0, 9),
              hostname: peer.hostname || '控制端',
              hop: 1,
              ts: Date.now()
            }
          ];
          sessions.set(sessionId, {
            sessionId,
            hostPeerId: hostEntry.peerId,
            hostDeviceId: hostEntry.deviceId,
            hostHostname: hostEntry.hostname,
            hostMonitors: hostEntry.monitors || [],
            ctrlPeerId: peerId,
            ctrlDeviceId: peer.deviceId || '',
            ctrlHostname: peer.hostname || '控制端',
            mode: msg.mode || 'desktop',
            allowRelay: hostEntry.allowRelay !== false,
            relayChain: initialChain
          });
          safeSend(ws, {
            type: 'connect-accepted',
            sessionId,
            targetId,
            hostPeerId: hostEntry.peerId,
            hostname: hostEntry.hostname,
            monitors: hostEntry.monitors || [],
            clientType: hostEntry.clientType || 'web',
            mode: msg.mode || 'desktop',
            allowRelay: hostEntry.allowRelay !== false,
            relayChain: initialChain
          });
          safeSend(hostEntry.ws, {
            type: 'incoming-session',
            sessionId,
            ctrlPeerId: peerId,
            mode: msg.mode || 'desktop',
            relayChain: initialChain,
            isLoopbackPair: hostEntry.peerId === peerId || (peer.isLoopback && peers.get(hostEntry.peerId)?.isLoopback)
          });
          break;
        }

        case 'relay-handoff': {
          const sess = sessions.get(msg.sessionId);
          if (!sess || sess.ctrlPeerId !== peerId) {
            safeSend(ws, { type: 'relay-error', error: '当前控制会话无效或已结束' });
            return;
          }
          const hostEntry = hosts.get(sess.hostDeviceId);
          const hostAllows = hostEntry ? hostEntry.allowRelay !== false : sess.allowRelay !== false;
          if (!hostAllows) {
            safeSend(ws, { type: 'relay-error', error: '被控端已关闭接力远控授权' });
            return;
          }
          const targetId = String(msg.targetDeviceId || '').replace(/\s+/g, '');
          const targetPeer = findOnlinePeerByDeviceId(targetId);
          if (!targetPeer) {
            safeSend(ws, { type: 'relay-error', error: '目标接收设备未在线，可改用“生成一次性接力码”传递' });
            return;
          }
          if (targetPeer.peerId === peerId) {
            safeSend(ws, { type: 'relay-error', error: '不能把控制权接力给自己' });
            return;
          }
          const batonCode = generateBatonCode(6);
          batons.set(batonCode, {
            batonCode,
            sessionId: sess.sessionId,
            fromPeerId: peerId,
            fromDeviceId: peer.deviceId || peerId.slice(0, 9),
            fromHostname: peer.hostname || sess.ctrlHostname || '上一棒控制端',
            targetDeviceId: targetId,
            hostPeerId: sess.hostPeerId,
            hostDeviceId: sess.hostDeviceId,
            hostHostname: sess.hostHostname,
            hostMonitors: sess.hostMonitors || [],
            mode: sess.mode,
            relayChain: sess.relayChain || [],
            note: String(msg.note || ''),
            expiresAt: Date.now() + BATON_TTL_MS
          });
          safeSend(targetPeer.ws, {
            type: 'relay-offer',
            batonCode,
            fromDeviceId: peer.deviceId || peerId.slice(0, 9),
            fromHostname: peer.hostname || sess.ctrlHostname || '伙伴电脑',
            hostDeviceId: sess.hostDeviceId,
            hostHostname: sess.hostHostname,
            relayChain: sess.relayChain || [],
            nextHop: (sess.relayChain || []).length + 1,
            note: String(msg.note || '')
          });
          safeSend(ws, {
            type: 'relay-sent',
            batonCode,
            targetDeviceId: targetId
          });
          break;
        }

        case 'relay-create-baton': {
          const sess = sessions.get(msg.sessionId);
          if (!sess || sess.ctrlPeerId !== peerId) {
            safeSend(ws, { type: 'relay-error', error: '仅当前主控方可以发起接力交接' });
            return;
          }
          const hostEntry = hosts.get(sess.hostDeviceId);
          const hostAllows = hostEntry ? hostEntry.allowRelay !== false : sess.allowRelay !== false;
          if (!hostAllows) {
            safeSend(ws, { type: 'relay-error', error: '被控端未开启接力远控权限' });
            return;
          }
          const batonCode = generateBatonCode(6);
          batons.set(batonCode, {
            batonCode,
            sessionId: sess.sessionId,
            fromPeerId: peerId,
            fromDeviceId: peer.deviceId || peerId.slice(0, 9),
            fromHostname: peer.hostname || sess.ctrlHostname || '控制端',
            targetDeviceId: '',
            hostPeerId: sess.hostPeerId,
            hostDeviceId: sess.hostDeviceId,
            hostHostname: sess.hostHostname,
            hostMonitors: sess.hostMonitors || [],
            mode: sess.mode,
            relayChain: sess.relayChain || [],
            note: String(msg.note || ''),
            expiresAt: Date.now() + BATON_TTL_MS
          });
          safeSend(ws, {
            type: 'relay-baton-created',
            batonCode,
            hostDeviceId: sess.hostDeviceId,
            hostHostname: sess.hostHostname,
            relayChain: sess.relayChain || [],
            expiresInSec: Math.round(BATON_TTL_MS / 1000)
          });
          break;
        }

        case 'relay-accept': {
          const code = String(msg.batonCode || '').trim().toUpperCase();
          const baton = batons.get(code);
          if (!baton || baton.expiresAt <= Date.now()) {
            batons.delete(code);
            safeSend(ws, { type: 'relay-error', error: '接力棒码无效或已过期' });
            return;
          }
          if (msg.deviceId && !peer.deviceId) {
            peer.deviceId = String(msg.deviceId).replace(/\s+/g, '');
          }
          if (msg.hostname) {
            peer.hostname = String(msg.hostname);
          }
          if (baton.targetDeviceId && peer.deviceId && baton.targetDeviceId !== peer.deviceId) {
            safeSend(ws, { type: 'relay-error', error: '该定向接力邀请不属于当前设备' });
            return;
          }
          const oldSess = sessions.get(baton.sessionId);
          const hostPeer = peers.get(baton.hostPeerId);
          const hostEntry = hosts.get(baton.hostDeviceId);
          if (!oldSess || !hostPeer) {
            batons.delete(code);
            safeSend(ws, { type: 'relay-error', error: '原远控会话或被控端已离线，无法接棒' });
            return;
          }
          if (hostEntry && hostEntry.allowRelay === false) {
            batons.delete(code);
            safeSend(ws, { type: 'relay-error', error: '被控端已关闭接力远控权限' });
            return;
          }

          batons.delete(code);
          purgeBatonsForSession(baton.sessionId);
          sessions.delete(baton.sessionId);

          const nextChain = [
            ...(baton.relayChain || []),
            {
              peerId,
              deviceId: peer.deviceId || peerId.slice(0, 9),
              hostname: peer.hostname || '接棒控制端',
              hop: (baton.relayChain || []).length + 1,
              ts: Date.now()
            }
          ];

          const newSessionId = crypto.randomBytes(8).toString('hex');
          sessions.set(newSessionId, {
            sessionId: newSessionId,
            hostPeerId: baton.hostPeerId,
            hostDeviceId: baton.hostDeviceId,
            hostHostname: baton.hostHostname,
            hostMonitors: baton.hostMonitors || [],
            ctrlPeerId: peerId,
            ctrlDeviceId: peer.deviceId || '',
            ctrlHostname: peer.hostname || '接棒控制端',
            mode: baton.mode || 'desktop',
            allowRelay: hostEntry ? hostEntry.allowRelay !== false : true,
            relayChain: nextChain
          });

          const prevCtrl = peers.get(baton.fromPeerId);
          if (prevCtrl) {
            safeSend(prevCtrl.ws, {
              type: 'relay-handed-off',
              sessionId: baton.sessionId,
              nextSessionId: newSessionId,
              nextDeviceId: peer.deviceId || peerId.slice(0, 9),
              nextHostname: peer.hostname || '伙伴电脑',
              relayChain: nextChain
            });
          }

          safeSend(ws, {
            type: 'connect-accepted',
            sessionId: newSessionId,
            targetId: baton.hostDeviceId,
            hostPeerId: baton.hostPeerId,
            hostname: baton.hostHostname,
            monitors: baton.hostMonitors || [],
            clientType: hostEntry ? hostEntry.clientType || 'web' : 'web',
            mode: baton.mode || 'desktop',
            allowRelay: hostEntry ? hostEntry.allowRelay !== false : true,
            isRelayHandoff: true,
            relayChain: nextChain
          });

          safeSend(hostPeer.ws, {
            type: 'incoming-session',
            sessionId: newSessionId,
            ctrlPeerId: peerId,
            mode: baton.mode || 'desktop',
            isRelayHandoff: true,
            relayChain: nextChain,
            isLoopbackPair: baton.hostPeerId === peerId || (peer.isLoopback && hostPeer.isLoopback)
          });
          break;
        }

        case 'relay-decline': {
          const code = String(msg.batonCode || '').trim().toUpperCase();
          const baton = batons.get(code);
          if (!baton) return;
          batons.delete(code);
          const fromPeer = peers.get(baton.fromPeerId);
          if (fromPeer) {
            safeSend(fromPeer.ws, {
              type: 'relay-declined',
              batonCode: code,
              byHostname: peer.hostname || peer.deviceId || '对方'
            });
          }
          break;
        }

        case 'signal':
        case 'native-frame':
        case 'native-input':
        case 'native-meta':
        case 'native-bulk': {
          const sess = sessions.get(msg.sessionId);
          if (!sess) return;
          if (peerId !== sess.ctrlPeerId && peerId !== sess.hostPeerId) return;
          const destPeerId = peerId === sess.ctrlPeerId ? sess.hostPeerId : sess.ctrlPeerId;
          const destPeer = peers.get(destPeerId);
          if (destPeer) {
            safeSend(destPeer.ws, {
              type: msg.type,
              sessionId: sess.sessionId,
              fromPeerId: peerId,
              payload: msg.payload
            });
          }
          break;
        }

        case 'end-session': {
          const sess = sessions.get(msg.sessionId);
          if (!sess) return;
          purgeBatonsForSession(sess.sessionId);
          const otherId = peerId === sess.ctrlPeerId ? sess.hostPeerId : sess.ctrlPeerId;
          const other = peers.get(otherId);
          if (other) safeSend(other.ws, { type: 'session-ended', sessionId: sess.sessionId });
          sessions.delete(msg.sessionId);
          break;
        }

        // Loopback bridge commands (for local host shell + TCP tunnels without polling HTTP)
        case 'host-shell-open': {
          if (!peer.isLoopback) return;
          try {
            hostBridge.openShell(
              msg.sessionId,
              (data) => safeSend(ws, { type: 'host-shell-data', sessionId: msg.sessionId, data }),
              (code) => safeSend(ws, { type: 'host-shell-exit', sessionId: msg.sessionId, code })
            );
          } catch (err) {
            safeSend(ws, { type: 'host-shell-data', sessionId: msg.sessionId, data: `\r\n[错误] ${err.message}\r\n` });
          }
          break;
        }
        case 'host-shell-write': {
          if (!peer.isLoopback) return;
          hostBridge.writeShell(msg.sessionId, String(msg.data || ''));
          break;
        }
        case 'host-shell-close': {
          if (!peer.isLoopback) return;
          hostBridge.closeShell(msg.sessionId);
          break;
        }
        case 'host-tunnel-open': {
          if (!peer.isLoopback) return;
          hostBridge.openTargetTcp(
            msg.connId,
            msg.host,
            msg.port,
            (connId, buf) => safeSend(ws, { type: 'host-tunnel-data', connId, dataBase64: buf.toString('base64') }),
            (connId, errMsg) => safeSend(ws, { type: 'host-tunnel-close', connId, error: errMsg || '' })
          );
          break;
        }
        case 'host-tunnel-data': {
          if (!peer.isLoopback) return;
          hostBridge.writeTargetTcp(msg.connId, Buffer.from(msg.dataBase64 || '', 'base64'));
          break;
        }
        case 'host-tunnel-close': {
          if (!peer.isLoopback) return;
          hostBridge.closeTargetTcp(msg.connId);
          break;
        }
        case 'ctrl-tunnel-start': {
          if (!peer.isLoopback) return;
          hostBridge
            .startLocalTunnelListener(
              msg.ruleId,
              msg.listenPort,
              msg.targetHost,
              msg.targetPort,
              (connId, targetHost, targetPort) =>
                safeSend(ws, { type: 'ctrl-tunnel-open', ruleId: msg.ruleId, connId, targetHost, targetPort }),
              (connId, buf) =>
                safeSend(ws, { type: 'ctrl-tunnel-data', connId, dataBase64: buf.toString('base64') }),
              (connId) => safeSend(ws, { type: 'ctrl-tunnel-close', connId })
            )
            .then((info) => safeSend(ws, { type: 'ctrl-tunnel-started', ...info }))
            .catch((err) => safeSend(ws, { type: 'ctrl-tunnel-error', ruleId: msg.ruleId, error: err.message }));
          break;
        }
        case 'ctrl-tunnel-stop': {
          if (!peer.isLoopback) return;
          hostBridge.stopLocalTunnelListener(msg.ruleId);
          break;
        }
        case 'ctrl-tunnel-data': {
          if (!peer.isLoopback) return;
          hostBridge.writeLocalTunnelClient(msg.connId, Buffer.from(msg.dataBase64 || '', 'base64'));
          break;
        }
        case 'ctrl-tunnel-close': {
          if (!peer.isLoopback) return;
          hostBridge.closeLocalTunnelClient(msg.connId);
          break;
        }
      }
    });

    ws.on('close', () => {
      peers.delete(peerId);
      if (peer.deviceId && hosts.get(peer.deviceId)?.peerId === peerId) {
        hosts.delete(peer.deviceId);
        broadcastPeersList();
      }
      for (const [sid, sess] of sessions.entries()) {
        if (sess.ctrlPeerId === peerId || sess.hostPeerId === peerId) {
          purgeBatonsForSession(sid);
          const otherId = peerId === sess.ctrlPeerId ? sess.hostPeerId : sess.ctrlPeerId;
          const other = peers.get(otherId);
          if (other) safeSend(other.ws, { type: 'session-ended', sessionId: sid });
          sessions.delete(sid);
        }
      }
    });
  });

  function listenOnPort(portToTry, allowIncrement) {
    return new Promise((resolve, reject) => {
      const onErr = (err) => {
        if (allowIncrement && err.code === 'EADDRINUSE' && portToTry > 0 && portToTry < preferredPort + 20) {
          server.removeListener('error', onErr);
          resolve(listenOnPort(portToTry + 1, true));
        } else {
          reject(err);
        }
      };
      server.once('error', onErr);
      server.listen(portToTry, '0.0.0.0', () => {
        server.removeListener('error', onErr);
        const addr = server.address();
        const activePort = addr && typeof addr === 'object' ? addr.port : portToTry;
        const lanUrls = getLanIpv4List().map((ip) => `http://${ip}:${activePort}`);
        resolve({ port: activePort, lanUrls });
      });
    });
  }

  return {
    server,
    wss,
    hostBridge,
    updater,
    start(allowIncrement = false) {
      return listenOnPort(preferredPort, allowIncrement).then((info) => {
        if (options.autoCheckOnStart !== false && updater.prefs.autoCheck) {
          const t = setTimeout(() => { updater.checkForUpdate().catch(() => {}); }, 2500);
          if (t.unref) t.unref();
        }
        return info;
      });
    },
    async stop() {
      wss.closeAll();
      await hostBridge.dispose();
      await new Promise((r) => server.close(() => r()));
    }
  };
}

if (require.main === module) {
  const srv = createSignalingServer();
  srv.start(false).then((info) => {
    console.log(`[WaterTube Signaling] Listening on http://0.0.0.0:${info.port}`);
    if (info.lanUrls.length) {
      console.log(`[WaterTube Signaling] LAN URLs: ${info.lanUrls.join(', ')}`);
    }
    if (process.env.SIGNAL_TOKEN) {
      console.log('[WaterTube Signaling] Token authentication enabled.');
    }
  });
}

module.exports = { createSignalingServer };
