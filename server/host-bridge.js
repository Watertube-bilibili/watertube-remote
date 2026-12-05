const fs = require('fs');
const os = require('os');
const path = require('path');
const net = require('net');
const dgram = require('dgram');
const EventEmitter = require('events');
const { spawn } = require('child_process');

const DISCOVERY_PORT = 8788;
const DISCOVERY_MAGIC = 'WATERTUBE_DISCOVER_V1';

function buildWolPacket(macAddress) {
  const cleaned = String(macAddress || '').replace(/[^0-9a-fA-F]/g, '');
  if (cleaned.length !== 12) {
    throw new Error(`Invalid MAC address: ${macAddress}`);
  }
  const macBytes = Buffer.from(cleaned, 'hex');
  const packet = Buffer.alloc(6 + 16 * 6);
  packet.fill(0xff, 0, 6);
  for (let i = 0; i < 16; i++) {
    macBytes.copy(packet, 6 + i * 6);
  }
  return packet;
}

function sendWolPacket(macAddress, broadcastIp = '255.255.255.255', port = 9) {
  const packet = buildWolPacket(macAddress);
  return new Promise((resolve, reject) => {
    const sock = dgram.createSocket('udp4');
    sock.once('error', (err) => {
      try { sock.close(); } catch {}
      reject(err);
    });
    sock.bind(() => {
      try {
        sock.setBroadcast(true);
        sock.send(packet, 0, packet.length, port, broadcastIp, (err) => {
          try { sock.close(); } catch {}
          if (err) reject(err);
          else resolve({ ok: true, mac: macAddress, bytes: packet.length, target: `${broadcastIp}:${port}` });
        });
      } catch (e) {
        try { sock.close(); } catch {}
        reject(e);
      }
    });
  });
}

function getLocalMacAddress() {
  const ifaces = os.networkInterfaces();
  for (const name of Object.keys(ifaces)) {
    for (const info of ifaces[name] || []) {
      if (!info.internal && info.mac && info.mac !== '00:00:00:00:00:00') {
        return info.mac.toUpperCase();
      }
    }
  }
  return '00:00:00:00:00:00';
}

function getLanIpv4List() {
  const ifaces = os.networkInterfaces();
  const ips = [];
  for (const name of Object.keys(ifaces)) {
    for (const info of ifaces[name] || []) {
      if (info.family === 'IPv4' && !info.internal) {
        ips.push(info.address);
      }
    }
  }
  return ips;
}

class HostBridge extends EventEmitter {
  constructor(options = {}) {
    super();
    this.rootDir = options.rootDir || path.resolve(__dirname, '..');
    const exeName = process.platform === 'win32'
      ? 'WaterTubeHost.exe'
      : process.platform === 'darwin'
      ? 'WaterTubeHostMac'
      : '';
    this.exePath = exeName ? path.join(this.rootDir, 'native', exeName) : '';
    this.permissions = {
      allowControl: true,
      allowFiles: true,
      allowTerminal: true,
      allowPortForward: true,
      allowRelay: true,
      autoRestoreOnDisconnect: true
    };
    this._proc = null;
    this._stdoutBuf = '';
    this._reqSeq = 1;
    this._pending = new Map();
    this._shells = new Map();
    this._targetSockets = new Map();
    this._localForwardServers = new Map();
    this._localForwardConns = new Map();
    this._lanPeers = new Map();
    this._discoverySock = null;
    this._discoveryTimer = null;
    this._hostAnnouncement = null;
  }

  setPermissions(next) {
    Object.assign(this.permissions, next || {});
    return { ...this.permissions };
  }

  ensureNative() {
    if (this._proc && !this._proc.killed) return true;
    if (!fs.existsSync(this.exePath)) return false;

    this._proc = spawn(this.exePath, [], {
      windowsHide: true,
      stdio: ['pipe', 'pipe', 'pipe']
    });

    this._proc.stdout.on('data', (chunk) => {
      this._stdoutBuf += chunk.toString('utf8');
      let nl;
      while ((nl = this._stdoutBuf.indexOf('\n')) !== -1) {
        const line = this._stdoutBuf.slice(0, nl).trim();
        this._stdoutBuf = this._stdoutBuf.slice(nl + 1);
        if (!line) continue;
        try {
          const msg = JSON.parse(line);
          if (msg.id && this._pending.has(msg.id)) {
            const { resolve, timer } = this._pending.get(msg.id);
            clearTimeout(timer);
            this._pending.delete(msg.id);
            resolve(msg);
          }
        } catch {}
      }
    });

    this._proc.on('exit', () => {
      for (const [, p] of this._pending) {
        clearTimeout(p.timer);
        p.resolve({ ok: false, error: 'Native helper exited' });
      }
      this._pending.clear();
      this._proc = null;
    });

    return true;
  }

  sendNative(cmd, expectReply = false) {
    if (!this.ensureNative()) {
      return Promise.resolve({ ok: false, error: 'WaterTubeHost.exe not built' });
    }
    const payload = { ...cmd };
    if (!expectReply) {
      try {
        this._proc.stdin.write(JSON.stringify(payload) + '\n');
        return Promise.resolve({ ok: true });
      } catch (err) {
        return Promise.resolve({ ok: false, error: err.message });
      }
    }

    const id = this._reqSeq++;
    payload.id = id;
    return new Promise((resolve) => {
      const timer = setTimeout(() => {
        this._pending.delete(id);
        resolve({ ok: false, error: 'Native command timeout' });
      }, 3000);
      this._pending.set(id, { resolve, timer });
      try {
        this._proc.stdin.write(JSON.stringify(payload) + '\n');
      } catch (err) {
        clearTimeout(timer);
        this._pending.delete(id);
        resolve({ ok: false, error: err.message });
      }
    });
  }

  async getMonitors() {
    const res = await this.sendNative({ type: 'monitors' }, true);
    if (res && res.ok && Array.isArray(res.monitors)) return res.monitors;
    return [{ index: 0, name: 'DISPLAY1', x: 0, y: 0, width: 1920, height: 1080, primary: true }];
  }

  async handleInputCommand(cmd) {
    if (!this.permissions.allowControl) {
      return { ok: false, error: 'Remote input disabled by host permissions' };
    }
    const allowed = new Set(['move', 'mouse', 'wheel', 'key', 'combo', 'releaseAll']);
    if (!allowed.has(cmd.type)) {
      return { ok: false, error: 'Unsupported input command' };
    }
    return this.sendNative(cmd, false);
  }

  async setPrivacy(enable, monitor = 0) {
    return this.sendNative({ type: 'privacy', enable: Boolean(enable), monitor }, true);
  }

  async setMute(enable) {
    return this.sendNative({ type: 'mute', enable: Boolean(enable) }, true);
  }

  async sendAnnotate(cmd) {
    return this.sendNative({ ...cmd, type: 'annotate' }, false);
  }

  async restoreOnDisconnect() {
    await this.sendNative({ type: 'releaseAll' }, false);
    if (this.permissions.autoRestoreOnDisconnect) {
      await this.setPrivacy(false, 0);
      await this.setMute(false);
      await this.sendNative({ type: 'annotate', action: 'clear' }, false);
    }
  }

  // --- Safe File Transfer ---
  getDownloadDir() {
    const dir = path.join(os.homedir(), 'Downloads', 'WaterTubeRemote');
    fs.mkdirSync(dir, { recursive: true });
    return dir;
  }

  listDirectory(targetDir) {
    if (!this.permissions.allowFiles) {
      throw new Error('File transfer disabled by host permissions');
    }
    const base = targetDir && targetDir.trim() ? path.resolve(targetDir) : os.homedir();
    const entries = fs.readdirSync(base, { withFileTypes: true }).slice(0, 200);
    const items = [];
    for (const ent of entries) {
      try {
        const full = path.join(base, ent.name);
        const st = fs.statSync(full);
        items.push({
          name: ent.name,
          path: full,
          isDir: ent.isDirectory(),
          size: ent.isDirectory() ? 0 : st.size,
          mtime: st.mtimeMs
        });
      } catch {}
    }
    items.sort((a, b) => (a.isDir === b.isDir ? a.name.localeCompare(b.name) : a.isDir ? -1 : 1));
    return { cwd: base, parent: path.dirname(base), items };
  }

  saveIncomingFileChunk({ transferId, fileName, offset, dataBase64, done }) {
    if (!this.permissions.allowFiles) {
      throw new Error('File transfer disabled by host permissions');
    }
    const safeName = path.basename(String(fileName || `file-${transferId}.bin`)).replace(/[<>:"/\\|?*]/g, '_');
    const outPath = path.join(this.getDownloadDir(), safeName);
    const buf = dataBase64 ? Buffer.from(dataBase64, 'base64') : Buffer.alloc(0);
    const flags = offset === 0 ? 'w' : 'a';
    if (buf.length > 0 || offset === 0) {
      fs.writeFileSync(outPath, buf, { flag: flags });
    }
    return { ok: true, path: outPath, name: safeName, bytesWritten: buf.length, done: Boolean(done) };
  }

  readFileBase64(filePath, offset = 0, length = 49152) {
    if (!this.permissions.allowFiles) {
      throw new Error('File transfer disabled by host permissions');
    }
    const resolved = path.resolve(filePath);
    const st = fs.statSync(resolved);
    if (!st.isFile()) throw new Error('Not a regular file');
    const fd = fs.openSync(resolved, 'r');
    try {
      const toRead = Math.min(length, Math.max(0, st.size - offset));
      const buf = Buffer.alloc(toRead);
      const read = fs.readSync(fd, buf, 0, toRead, offset);
      return {
        name: path.basename(resolved),
        size: st.size,
        offset,
        eof: offset + read >= st.size,
        dataBase64: buf.subarray(0, read).toString('base64')
      };
    } finally {
      fs.closeSync(fd);
    }
  }

  // --- Remote PowerShell Terminal ---
  openShell(sessionId, onOutput, onExit) {
    if (!this.permissions.allowTerminal) {
      throw new Error('Remote terminal disabled by host permissions');
    }
    this.closeShell(sessionId);
    const ps = spawn('powershell.exe', ['-NoLogo', '-NoProfile'], {
      cwd: os.homedir(),
      windowsHide: true,
      stdio: ['pipe', 'pipe', 'pipe']
    });
    ps.stdout.on('data', (d) => onOutput(d.toString('utf8')));
    ps.stderr.on('data', (d) => onOutput(d.toString('utf8')));
    ps.on('exit', (code) => {
      this._shells.delete(sessionId);
      if (onExit) onExit(code);
    });
    this._shells.set(sessionId, ps);
    return true;
  }

  writeShell(sessionId, text) {
    const ps = this._shells.get(sessionId);
    if (!ps || ps.killed) return false;
    ps.stdin.write(text);
    return true;
  }

  closeShell(sessionId) {
    const ps = this._shells.get(sessionId);
    if (ps) {
      try { ps.kill(); } catch {}
      this._shells.delete(sessionId);
    }
  }

  // --- TCP Port Forwarding (Host Target Side & Controller Listener Side) ---
  openTargetTcp(connId, host, port, onData, onClose) {
    if (!this.permissions.allowPortForward) {
      onClose(connId, 'Port forwarding disabled by host permissions');
      return;
    }
    const sock = net.createConnection({ host: host || '127.0.0.1', port: Number(port) });
    this._targetSockets.set(connId, sock);
    sock.on('data', (buf) => onData(connId, buf));
    sock.on('close', () => {
      this._targetSockets.delete(connId);
      onClose(connId);
    });
    sock.on('error', (err) => {
      this._targetSockets.delete(connId);
      onClose(connId, err.message);
    });
  }

  writeTargetTcp(connId, buf) {
    const sock = this._targetSockets.get(connId);
    if (sock && !sock.destroyed) sock.write(buf);
  }

  closeTargetTcp(connId) {
    const sock = this._targetSockets.get(connId);
    if (sock) {
      try { sock.destroy(); } catch {}
      this._targetSockets.delete(connId);
    }
  }

  startLocalTunnelListener(ruleId, listenPort, targetHost, targetPort, onOpen, onData, onClose) {
    this.stopLocalTunnelListener(ruleId);
    return new Promise((resolve, reject) => {
      let seq = 1;
      const server = net.createServer((clientSock) => {
        const connId = `${ruleId}-${seq++}`;
        this._localForwardConns.set(connId, clientSock);
        onOpen(connId, targetHost, targetPort);
        clientSock.on('data', (buf) => onData(connId, buf));
        clientSock.on('close', () => {
          this._localForwardConns.delete(connId);
          onClose(connId);
        });
        clientSock.on('error', () => {
          this._localForwardConns.delete(connId);
          onClose(connId);
        });
      });
      server.once('error', reject);
      server.listen(Number(listenPort), '127.0.0.1', () => {
        const addr = server.address();
        this._localForwardServers.set(ruleId, server);
        resolve({ ruleId, listenPort: addr.port, targetHost, targetPort });
      });
    });
  }

  writeLocalTunnelClient(connId, buf) {
    const sock = this._localForwardConns.get(connId);
    if (sock && !sock.destroyed) sock.write(buf);
  }

  closeLocalTunnelClient(connId) {
    const sock = this._localForwardConns.get(connId);
    if (sock) {
      try { sock.destroy(); } catch {}
      this._localForwardConns.delete(connId);
    }
  }

  stopLocalTunnelListener(ruleId) {
    const srv = this._localForwardServers.get(ruleId);
    if (srv) {
      try { srv.close(); } catch {}
      this._localForwardServers.delete(ruleId);
    }
  }

  // --- UDP LAN Auto Discovery ---
  startLanDiscovery(announcement) {
    this._hostAnnouncement = announcement;
    if (this._discoverySock) return;
    try {
      const sock = dgram.createSocket({ type: 'udp4', reuseAddr: true });
      this._discoverySock = sock;

      sock.on('error', () => {});
      sock.on('message', (msg, rinfo) => {
        try {
          const parsed = JSON.parse(msg.toString('utf8'));
          if (parsed.magic !== DISCOVERY_MAGIC || !parsed.deviceId) return;
          this._lanPeers.set(parsed.deviceId, {
            deviceId: parsed.deviceId,
            hostname: parsed.hostname || 'Windows PC',
            ip: rinfo.address,
            port: parsed.port || 8787,
            mac: parsed.mac || '',
            self: this._hostAnnouncement && parsed.deviceId === this._hostAnnouncement.deviceId,
            lastSeen: Date.now()
          });
        } catch {}
      });

      sock.bind(DISCOVERY_PORT, () => {
        try { sock.setBroadcast(true); } catch {}
        this._broadcastPresence();
        this._discoveryTimer = setInterval(() => this._broadcastPresence(), 4000);
      });
    } catch {}
  }

  _broadcastPresence() {
    if (!this._discoverySock || !this._hostAnnouncement) return;
    const payload = Buffer.from(
      JSON.stringify({
        magic: DISCOVERY_MAGIC,
        deviceId: this._hostAnnouncement.deviceId,
        hostname: this._hostAnnouncement.hostname || os.hostname(),
        port: this._hostAnnouncement.port || 8787,
        mac: getLocalMacAddress()
      }),
      'utf8'
    );
    try {
      this._discoverySock.send(payload, 0, payload.length, DISCOVERY_PORT, '255.255.255.255');
    } catch {}
  }

  getLanPeers() {
    const now = Date.now();
    const res = [];
    for (const [id, peer] of this._lanPeers.entries()) {
      if (now - peer.lastSeen > 15000) {
        this._lanPeers.delete(id);
      } else {
        res.push(peer);
      }
    }
    return res;
  }

  async dispose() {
    if (this._discoveryTimer) clearInterval(this._discoveryTimer);
    if (this._discoverySock) { try { this._discoverySock.close(); } catch {} this._discoverySock = null; }
    for (const id of this._shells.keys()) this.closeShell(id);
    for (const id of this._targetSockets.keys()) this.closeTargetTcp(id);
    for (const id of this._localForwardServers.keys()) this.stopLocalTunnelListener(id);
    for (const id of this._localForwardConns.keys()) this.closeLocalTunnelClient(id);
    await this.restoreOnDisconnect();
    if (this._proc) {
      try { this._proc.kill(); } catch {}
      this._proc = null;
    }
  }
}

module.exports = {
  HostBridge,
  buildWolPacket,
  sendWolPacket,
  getLocalMacAddress,
  getLanIpv4List
};
