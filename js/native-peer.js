// Controller for the Windows rtc-v1 wire format. Signaling, UI and device
// discovery stay with the caller. This module never requests capture access.
(function (root) {
  'use strict';
  const maxImage = 8 * 1024 * 1024;
  const qualities = new Set(['unlimited', 'native', '1080p', '720p', '540p']);
  const noRoute = '无法建立 WebRTC 连接，请检查网络或配置 TURN 中继。';

  function iceConfiguration(urls) {
    const servers = [];
    for (const url of Array.isArray(urls) ? urls : []) {
      if (typeof url !== 'string' || url.length > 1024) continue;
      if (/^stun:[a-z0-9.-]+(?::[0-9]{1,5})?$/i.test(url)) servers.push({ urls: url });
      const turn = /^(turns?):(?:\/\/)?([^:@/\s]+):([^@/\s]+)@([a-z0-9.-]+(?::[0-9]{1,5})?(?:\?transport=(?:tcp|udp))?)$/i.exec(url);
      if (!turn) continue;
      try {
        servers.push({
          urls: turn[1] + ':' + turn[4],
          username: decodeURIComponent(turn[2]),
          credential: decodeURIComponent(turn[3])
        });
      } catch { /* Ignore an invalid URI without logging credentials. */ }
    }
    return servers;
  }

  async function bytesOf(data) {
    if (data instanceof ArrayBuffer) return new Uint8Array(data);
    if (ArrayBuffer.isView(data)) return new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    if (data && typeof data.arrayBuffer === 'function') return new Uint8Array(await data.arrayBuffer());
    throw new Error('Expected binary data');
  }

  // A mobile document provider may stop responding while a file is in use.
  // Keep only the current read interruptible; racing every chunk against the
  // same long-lived promise would retain callbacks for the whole transfer.
  async function readFileChunk(op, file, start, end) {
    let timeout;
    try {
      return await new Promise((resolve, reject) => {
        op.stopRead = resolve;
        timeout = setTimeout(() => reject(new Error('读取文件超时，请重新选择文件。')), 30000);
        bytesOf(file.slice(start, end)).then(resolve, reject);
      });
    } finally {
      clearTimeout(timeout);
      op.stopRead = null;
    }
  }

  function approvedMonitors(list) {
    if (!Array.isArray(list)) return [];
    const monitors = [];
    for (const item of list.slice(0, 16)) {
      // Never shift an index onto a different monitor by skipping a bad entry.
      if (!item || ![item.width, item.height].every(n => Number.isInteger(n) && n > 0 && n <= 65535)) break;
      monitors.push({ width: item.width, height: item.height, primary: item.primary === true });
    }
    return monitors;
  }

  class WaterTubeNativePeer {
    constructor(options) {
      const { sessionId, pin, iceServers, viewOnly, connectTimeoutMs, ...callbacks } = options;
      this.cb = callbacks;
      this.sessionId = sessionId;
      this.pin = String(pin ?? '');
      this.iceServers = iceConfiguration(iceServers);
      this.connectTimeout = Math.min(300000, Math.max(5000, Number(connectTimeoutMs) || 22000));
      this.viewOnly = !!viewOnly;
      this.approved = false;
      this.canControl = false;
      this.allowFiles = false;
      this.monitor = 0;
      this.monitorRevision = 0;
      this.awaitingMonitor = false;
      this.closed = false;
      this.pendingIce = [];
      this.signalQueue = Promise.resolve();
      this.imageQueue = Promise.resolve();
      this.metaQueue = Promise.resolve();
      this.queuedBytes = 0;
      this.queuedMessages = 0;
      this.route = '';
    }

    async start() {
      if (this.closed || this.pc) return;
      if (!root.RTCPeerConnection) {
        this.fail('当前浏览器不支持 WebRTC，请升级浏览器或 Android 系统 WebView。');
        return;
      }
      try {
        this.encoder = new TextEncoder();
        this.decoder = new TextDecoder('utf-8', { fatal: true });
        this.cb.onStatus?.('connecting');
        const pc = this.pc = new root.RTCPeerConnection({ iceServers: this.iceServers });
        this.iceServers = [];
        const local = [];
        let offered = false;
        pc.onicecandidate = ({ candidate }) => {
          if (this.closed || !candidate?.candidate) return;
          const packet = { type: 'candidate', candidate: candidate.candidate, mid: candidate.sdpMid || '0' };
          if (offered) this.cb.onSignal(packet);
          else local.push(packet);
        };
        pc.onconnectionstatechange = pc.oniceconnectionstatechange = () => {
          if (this.closed) return;
          const states = [pc.connectionState, pc.iceConnectionState];
          if (states.includes('failed')) this.fail(noRoute);
          else if (states.includes('closed')) this.close();
          else if (states.includes('disconnected')) {
            if (!this.disconnectTimer) this.disconnectTimer = setTimeout(() => this.fail('远端连接已中断。'), 8000);
          } else {
            clearTimeout(this.disconnectTimer);
            this.disconnectTimer = null;
          }
        };
        this.control = pc.createDataChannel('watertube.control.v1', { negotiated: true, ordered: true, id: 0 });
        this.frames = pc.createDataChannel('watertube.frames.v1', { negotiated: true, ordered: true, id: 1 });
        for (const channel of [this.control, this.frames]) {
          channel.binaryType = 'arraybuffer';
          channel.onopen = () => this.pair();
          channel.onclose = () => this.close();
          channel.onerror = () => this.fail('远端数据通道已中断。');
        }
        this.control.onmessage = ({ data }) => this.enqueue('metaQueue', data);
        this.frames.onmessage = ({ data }) => this.enqueue('imageQueue', data);
        this.timeout = setTimeout(() => this.fail(noRoute), this.connectTimeout);
        const offer = await pc.createOffer();
        if (this.closed) return;
        await pc.setLocalDescription(offer);
        if (this.closed) return;
        this.cb.onSignal({ type: 'offer', sdp: offer.sdp });
        offered = true;
        for (const candidate of local) this.cb.onSignal(candidate);
      } catch { this.fail('无法启动 WebRTC，请检查浏览器版本和 STUN 或 TURN 配置。'); }
    }

    handleSignal(payload) {
      this.signalQueue = this.signalQueue.then(async () => {
        if (this.closed || !this.pc || !payload) return;
        if (payload.type === 'answer' && !this.pc.remoteDescription) {
          await this.pc.setRemoteDescription({ type: 'answer', sdp: payload.sdp });
          for (const candidate of this.pendingIce.splice(0)) await this.addCandidate(candidate);
        } else if (payload.type === 'candidate' && typeof payload.candidate === 'string') {
          const candidate = { candidate: payload.candidate.replace(/^a=/, ''), sdpMid: payload.mid || '0' };
          if (this.pc.remoteDescription) await this.addCandidate(candidate);
          else if (this.pendingIce.length < 64) this.pendingIce.push(candidate);
        }
      }).catch(() => this.fail('无法协商连接，请检查两端版本。'));
      return this.signalQueue;
    }

    async addCandidate(candidate) {
      if (this.closed) return;
      try { await this.pc.addIceCandidate(candidate); }
      catch { /* ICE can still succeed using other interfaces. */ }
    }

    enqueue(queue, data) {
      if (this.closed) return;
      const size = data?.byteLength ?? data?.size;
      const image = queue === 'imageQueue';
      // Keep Blob conversions and asynchronous canvas draws in wire order.
      // The other stream can still deliver consent and latency messages.
      if (!size || size > (image ? maxImage : 262144) ||
          this.queuedBytes + size > 3 * maxImage || this.queuedMessages >= 512)
        return this.fail('收到的数据过多，已断开连接。');
      this.queuedBytes += size;
      this.queuedMessages++;
      this[queue] = this[queue].then(async () => {
        try {
          if (this.closed) return;
          const bytes = await bytesOf(data);
          if (image) await this.handleImage(bytes);
          else this.handleMeta(bytes);
        } catch { this.fail(image ? '无法读取远端画面。' : '远端会话消息无效。'); }
        finally { this.queuedBytes -= size; this.queuedMessages--; }
      });
    }

    pair() {
      if (this.closed || this.paired || this.control.readyState !== 'open' || this.frames.readyState !== 'open') return;
      this.paired = true;
      clearTimeout(this.timeout);
      this.timeout = setTimeout(() => this.fail('等待对方确认超时。'), 55000);
      const pin = this.pin;
      this.pin = '';
      if (!this.send('native-meta', { type: 'pair', pin })) return this.fail(noRoute);
      this.cb.onStatus?.('awaiting-approval');
      this.updateRoute();
    }

    async updateRoute() {
      let route = 'connected';
      try {
        const stats = await this.pc.getStats();
        let pair;
        stats.forEach(stat => {
          if (stat.type === 'transport' && stat.selectedCandidatePairId) pair = stats.get(stat.selectedCandidatePairId);
          else if (!pair && stat.type === 'candidate-pair' && stat.nominated && stat.state === 'succeeded') pair = stat;
        });
        if (pair) {
          const types = [stats.get(pair.localCandidateId)?.candidateType, stats.get(pair.remoteCandidateId)?.candidateType];
          if (types.includes('relay')) route = 'relay';
          else if (types.every(t => ['host', 'srflx', 'prflx'].includes(t))) route = 'direct';
        }
      } catch { /* Optional stats are unavailable in some WebViews. */ }
      if (this.closed || this.route === route) return;
      this.route = route;
      this.cb.onStatus?.(route);
    }

    handleMeta(bytes) {
      if (this.closed || !this.paired || bytes.length > 262144) return;
      const packet = JSON.parse(this.decoder.decode(bytes));
      if (packet.sessionId !== this.sessionId) return;
      const msg = packet.payload;
      if (packet.type === 'native-bulk' && this.upload && this.approved && this.allowFiles) {
        const op = this.upload;
        if (op.reply || op.error || msg?.transferId !== op.transferId) return;
        if (msg.type !== 'file-error' && !(msg.type === 'file-saved' && op.sent)) return;
        op.reply = msg;
        op.finish();
        this.cb.onFileReply?.(msg);
        return;
      }
      if (packet.type !== 'native-meta') return;
      if (msg?.type === 'denied') return this.fail('对方拒绝了请求，或连接密码错误。');
      if (!this.approved && msg?.type === 'approved') {
        clearTimeout(this.timeout);
        this.approved = true;
        this.canControl = msg.control === true;
        this.allowFiles = msg.files === true;
        this.supportsMonitorRevision = msg.monitorRevision === true;
        if (!this.canControl) this.viewOnly = true;
        this.heartbeat = setInterval(() => {
          this.send('native-meta', { type: 'ping', ts: Date.now() });
          this.updateRoute();
        }, 3000);
        this.cb.onStatus?.('approved');
        this.cb.onApproved?.({ control: this.canControl, files: this.allowFiles, monitors: approvedMonitors(msg.monitors) });
      } else if (this.approved && msg?.type === 'pong') this.cb.onMeta?.(msg);
    }

    async handleImage(bytes) {
      if (this.closed || !this.paired || bytes.length < 6 || bytes.length > maxImage) return;
      // A zero width/height marks an ordered piece of a large frame. No
      // untrusted length is allocated until its size and position are checked.
      const header = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
      if (header.getUint32(0, true) === 0) {
        if (bytes.length <= 12) throw new Error('Empty chunk');
        const total = header.getUint32(4, true);
        const offset = header.getUint32(8, true);
        if (total > maxImage || total < 6 || offset + bytes.length - 12 > total) throw new Error('Bad length');
        if (offset === 0) {
          this.partial = new Uint8Array(total);
          this.used = 0;
        }
        if (offset !== this.used || this.partial?.length !== total) throw new Error('Out-of-order frame');
        this.partial.set(bytes.subarray(12), offset);
        this.used += bytes.length - 12;
        if (this.used < total) return;
        bytes = this.partial;
      }
      this.partial = null;
      const width = bytes[0] | (bytes[1] << 8);
      const height = bytes[2] | (bytes[3] << 8);
      let start = 5 + bytes[4];
      if (!width || !height || start >= bytes.length || this.decoder.decode(bytes.subarray(5, start)) !== this.sessionId)
        throw new Error('Invalid frame');
      // Only negotiated switches use WTM1 followed by a little-endian int32.
      // Untagged images remain valid for legacy hosts and the initial screen.
      const revision = this.monitorRevision;
      const tagged = bytes[start] === 0x57 && bytes[start + 1] === 0x54 &&
        bytes[start + 2] === 0x4d && bytes[start + 3] === 0x31;
      const matches = revision === 0 ? !tagged : tagged && bytes.length > start + 8 &&
        new DataView(bytes.buffer, bytes.byteOffset + start + 4, 4).getInt32(0, true) === revision;
      if (this.approved && matches) {
        if (tagged) start += 8;
        await this.cb.onFrame?.(bytes.subarray(start), width, height);
        if (revision === this.monitorRevision) this.awaitingMonitor = false;
      }
      // Frames can race approval or a newer screen request on the other SCTP
      // stream. Always ACK complete stale frames so the host can send the next.
      if (!this.closed && this.frames.readyState === 'open') this.frames.send(new Uint8Array([0]));
    }

    send(type, payload) {
      if (this.closed || this.control?.readyState !== 'open') return false;
      if (type === 'native-input') {
        if (!this.approved || ((!this.canControl || this.viewOnly) &&
            !['monitor', 'stream-config'].includes(payload.type))) return false;
      } else if (type === 'native-bulk') {
        if (!this.canSendFiles || !this.upload || payload.transferId !== this.upload.transferId ||
            !['file-chunk', 'file-cancel'].includes(payload.type)) return false;
      } else if (type !== 'native-meta') return false;
      try {
        const message = JSON.stringify({ type, sessionId: this.sessionId, payload });
        this.control.send(this.encoder.encode(message));
        return true;
      } catch { this.fail('无法发送控制消息。'); return false; }
    }

    setStream(quality = 'native', fps = 60, monitor) {
      if (!this.approved || this.closed || !qualities.has(quality)) return false;
      if (monitor != null && Number.isInteger(monitor) && monitor >= 0 && monitor < 16 && monitor !== this.monitor) {
        const change = { type: 'monitor', monitor };
        if (this.supportsMonitorRevision) change.revision = this.monitorRevision % 0x7fffffff + 1;
        if (!this.send('native-input', change)) return false;
        this.monitor = monitor;
        if (change.revision) {
          this.monitorRevision = change.revision;
          this.awaitingMonitor = true;
        }
      }
      const target = quality === 'unlimited' ? 144 : Math.max(15, Math.min(144, Math.round(Number(fps) || 60)));
      return this.send('native-input', { type: 'stream-config', quality, fps: target });
    }

    setViewOnly(on) {
      if (on && !this.viewOnly) {
        this.cancelFile();
        this.sendInput({ type: 'releaseAll' });
      }
      this.viewOnly = !!on || (this.approved && !this.canControl);
    }

    sendInput(input) {
      if (this.closed || !this.approved || !this.canControl || this.viewOnly || !input) return false;
      if (this.awaitingMonitor && input.type !== 'releaseAll') return false;
      if (!['move', 'mouse', 'wheel', 'key', 'releaseAll', 'text'].includes(input.type)) return false;
      if (input.type === 'text' && (typeof input.text !== 'string' || !input.text.length ||
          input.text.length > 500 || /[\x00-\x08\x0b-\x1f\x7f-\x9f\ud800-\udfff]/u.test(input.text))) return false;
      if (input.type === 'move' && this.control.bufferedAmount > 65536) return false;
      return this.send('native-input', { ...input, monitor: this.monitor });
    }

    get canSendFiles() {
      return !this.closed && this.approved && this.allowFiles && this.canControl && !this.viewOnly;
    }

    get awaitingFileReceipt() { return !!this.upload?.sent && !this.upload.reply; }

    // The receiver commits the last chunk before it can see a later cancel.
    cancelFile(reason = '已取消文件传输。', abandon = false) {
      const op = this.upload;
      if (!op || op.error || op.reply || (op.sent && !abandon)) return;
      op.error = new Error(reason);
      if (op.started && !op.sent && !this.closed) this.send('native-bulk', { type: 'file-cancel', transferId: op.transferId });
      op.finish();
    }

    async sendFile(file, onProgress) {
      if (!this.canSendFiles) throw new Error('当前会话不允许发送文件。');
      if (this.upload) throw new Error('正在发送上一个文件。');
      if (!Number.isSafeInteger(file?.size) || file.size < 0 || file.size > 1024 ** 3)
        throw new Error('单个文件不能超过 1 GB。');
      const fileName = file.name;
      if (typeof fileName !== 'string' || !fileName.trim() || fileName.length > 220 ||
          /[<>:"/\\|?*\x00-\x1f]|[. ]$|^(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)/i.test(fileName))
        throw new Error('文件名无效，请重命名后再发送。');
      const transferId = Array.from(root.crypto.getRandomValues(new Uint8Array(16)),
        n => n.toString(16).padStart(2, '0')).join('');
      const op = this.upload = { transferId };
      const finished = new Promise(resolve => {
        op.finish = () => { op.stopRead?.(); resolve(); };
      });
      let timeout;
      try {
        // Leave room for live controls on the ordered stream. Never load the
        // entire file, and stop reading on a negative response or permission change.
        let offset = 0;
        do {
          const started = Date.now();
          while (!op.reply && !op.error && this.control.bufferedAmount > 256 * 1024) {
            if (Date.now() - started > 30000) throw new Error('发送超时，请检查网络。');
            await new Promise(resolve => setTimeout(resolve, 20));
          }
          if (op.reply || op.error) break;
          const end = Math.min(file.size, offset + 32768);
          const bytes = await readFileChunk(op, file, offset, end);
          if (op.reply || op.error) break;
          if (bytes.length !== end - offset) throw new Error('无法完整读取文件。');
          op.started = true;
          const done = end === file.size;
          if (!this.send('native-bulk', { type: 'file-chunk', transferId, fileName, offset,
            dataBase64: root.btoa(String.fromCharCode(...bytes)), done }))
            throw new Error('无法发送文件，连接或权限已改变。');
          op.sent = done;
          offset = end;
          onProgress?.(offset, file.size);
        } while (!op.sent);
        timeout = setTimeout(() => this.cancelFile('等待回执超时，文件可能已保存，请向对方确认。', true), 60000);
        await finished;
        if (op.error) throw op.error;
        if (op.reply.type !== 'file-saved') throw new Error('对方未能保存文件，请检查文件名或是否已存在同名文件。');
        return op.reply;
      } finally {
        clearTimeout(timeout);
        if (!op.sent) this.cancelFile();
        this.upload = null;
      }
    }

    fail(message) {
      if (this.closed) return;
      this.close('failed', message);
      this.cb.onError?.(message);
    }

    close(state = 'closed', message) {
      if (this.closed) return;
      this.closed = true;
      this.cancelFile(this.awaitingFileReceipt ? '已断开，文件可能已保存，请向对方确认。' : '连接已断开，文件传输已停止。', true);
      clearTimeout(this.timeout);
      clearTimeout(this.disconnectTimer);
      clearInterval(this.heartbeat);
      this.approved = this.canControl = this.allowFiles = false;
      this.pin = '';
      this.iceServers = this.pendingIce = [];
      this.partial = null;
      for (const item of [this.control, this.frames, this.pc]) {
        try { item?.close(); } catch { /* already closed */ }
      }
      this.cb.onStatus?.(state, message);
    }
  }

  // Translate canvas pointer events into normalized rtc-v1 input. Zoom and pan
  // are entirely local, including in view-only sessions.
  const clamp = (v, min, max) => Math.min(max, Math.max(min, v));
  const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  const center = (a, b) => ({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });
  const mouseButtons = ['left', 'middle', 'right'];

  class WaterTubeTouch {
    constructor({ canvas, stage, isViewOnly, onInput, onZoom }) {
      this.canvas = canvas;
      this.stage = stage;
      this.isViewOnly = isViewOnly;
      this.onInput = onInput;
      this.onZoom = onZoom;
      this.mode = 'touch';
      this.touches = new Map();
      this.reset();
      canvas.addEventListener('contextmenu', e => e.preventDefault());
      canvas.addEventListener('pointerdown', e => this.down(e));
      canvas.addEventListener('pointermove', e => this.move(e));
      canvas.addEventListener('pointerup', e => this.up(e));
      const cancelled = e => {
        if (this.touches.has(e.pointerId) || this.mouse?.id === e.pointerId) this.release();
      };
      canvas.addEventListener('pointercancel', cancelled);
      canvas.addEventListener('lostpointercapture', cancelled);
      canvas.addEventListener('wheel', e => this.wheel(e), { passive: false });
      canvas.addEventListener('blur', () => this.release());
      root.addEventListener?.('blur', () => this.release());
      root.addEventListener?.('pagehide', () => this.release());
      root.document?.addEventListener('visibilitychange', () => { if (root.document.hidden) this.release(); });
      if (root.ResizeObserver) {
        this.observer = new root.ResizeObserver(() => this.transform());
        this.observer.observe(stage);
      }
    }

    release() {
      const held = !!(this.mouse || this.gesture?.kind === 'drag');
      const ids = Array.from(this.touches.keys());
      if (this.mouse) ids.push(this.mouse.id);
      this.touches.clear();
      this.mouse = this.gesture = null;
      for (const id of ids) {
        if (this.canvas.hasPointerCapture?.(id)) this.canvas.releasePointerCapture(id);
      }
      if (held) this.input({ type: 'releaseAll' });
    }

    setMode(mode) {
      if (!['trackpad', 'touch'].includes(mode) || mode === this.mode) return;
      this.release();
      this.mode = mode;
    }

    reset() {
      this.release();
      this.cursor = { x: 0.5, y: 0.5 };
      this.scale = 1;
      this.panX = this.panY = 0;
      this.transform();
      this.onZoom?.(1);
    }

    // The display is object-fit:contain inside an untransformed stage. Compute
    // the image bounds without counting the black bars as remote desktop area.
    bounds() {
      const { left, top, width, height } = this.stage.getBoundingClientRect();
      const fit = Math.min(width / this.canvas.width, height / this.canvas.height) * this.scale;
      return { x: left + width / 2, y: top + height / 2, width, height,
        w: this.canvas.width * fit, h: this.canvas.height * fit };
    }

    transform() {
      const b = this.bounds();
      const mx = Math.max(0, (b.w - b.width) / 2);
      const my = Math.max(0, (b.h - b.height) / 2);
      this.panX = clamp(this.panX, -mx, mx);
      this.panY = clamp(this.panY, -my, my);
      this.canvas.style.transform = this.scale === 1 ? '' :
        'translate(' + this.panX + 'px,' + this.panY + 'px) scale(' + this.scale + ')';
    }

    zoomBy(factor, anchor = this.bounds(), target = anchor) {
      if (!(factor > 0) || !Number.isFinite(factor)) return;
      const b = this.bounds();
      const next = clamp(this.scale * factor, 1, 5);
      const ratio = next / this.scale;
      this.panX = target.x - b.x - (anchor.x - b.x - this.panX) * ratio;
      this.panY = target.y - b.y - (anchor.y - b.y - this.panY) * ratio;
      this.scale = next;
      this.transform();
      if (ratio !== 1) this.onZoom?.(this.scale);
    }

    point(p, clip = false) {
      const b = this.bounds();
      if (!b.w || !b.h) return;
      const x = (p.x - b.x - this.panX) / b.w + 0.5;
      const y = (p.y - b.y - this.panY) / b.h + 0.5;
      if (!clip && (x < 0 || x > 1 || y < 0 || y > 1)) return;
      return { x: clamp(x, 0, 1), y: clamp(y, 0, 1) };
    }

    input(packet) {
      if (!this.canvas.hidden && !this.isViewOnly()) this.onInput(packet);
    }

    pointer(pos, button, action) {
      if (!pos || this.isViewOnly()) return;
      this.cursor = pos;
      this.input(button ? { type: 'mouse', button, action, ...pos } : { type: 'move', ...pos });
    }

    wheel(e) {
      const p = { x: e.clientX, y: e.clientY };
      const pos = this.point(p);
      if (!pos) return;
      e.preventDefault();
      if (e.ctrlKey) return this.zoomBy(Math.exp(-e.deltaY / 240), p);
      if (this.isViewOnly()) return;
      this.pointer(pos);
      this.input({ type: 'wheel', dx: 120 * Math.sign(e.deltaX), dy: -120 * Math.sign(e.deltaY) });
    }

    down(e) {
      if (this.canvas.hidden) return;
      const p = { x: e.clientX, y: e.clientY };
      const direct = this.point(p);
      const touch = e.pointerType === 'touch';
      if (!touch && (!direct || !mouseButtons[e.button] || this.touches.size || this.isViewOnly())) return;
      if (this.mouse || this.touches.has(e.pointerId)) return;
      e.preventDefault();
      this.canvas.focus({ preventScroll: true });
      try { this.canvas.setPointerCapture?.(e.pointerId); }
      catch { return; } // The pointer can end while focus moves away from the IME.
      if (!touch) {
        this.mouse = { id: e.pointerId, button: mouseButtons[e.button] };
        this.pointer(direct, this.mouse.button, 'down');
        return;
      }

      this.touches.set(e.pointerId, p);
      if (this.touches.size === 1) {
        this.gesture = { kind: 'tap', start: p, at: e.timeStamp, local: this.isViewOnly(),
          pos: this.mode === 'touch' ? direct : this.cursor };
        return;
      }
      const previous = this.gesture.kind;
      if (previous === 'drag') this.pointer(this.cursor, 'left', 'up');
      if (this.touches.size > 2 || previous === 'ignore') {
        this.gesture = { kind: 'ignore' };
        return;
      }
      const [a, b] = this.touches.values();
      this.gesture = { kind: 'pair', mid: center(a, b), gap: distance(a, b),
        canClick: previous === 'tap', local: this.gesture.local || this.isViewOnly(), at: e.timeStamp, dx: 0, dy: 0 };
    }

    move(e) {
      const p = { x: e.clientX, y: e.clientY };
      if (e.pointerType !== 'touch') {
        if (e.buttons && !this.mouse) return;
        if (!this.touches.size && (!this.mouse || e.pointerId === this.mouse.id))
          this.pointer(this.point(p, !!this.mouse));
        return;
      }
      const prev = this.touches.get(e.pointerId);
      if (!prev) return;
      const g = this.gesture;
      this.touches.set(e.pointerId, p);
      if (g.kind === 'ignore') return;
      if (this.touches.size === 2) {
        // Pointer events arrive separately for each finger. Read both positions
        // together so a parallel swipe is not mistaken for an initial pinch.
        if (!root.requestAnimationFrame) return this.twoFingers();
        if (!g.queued) {
          g.queued = true;
          root.requestAnimationFrame(() => {
            if (this.gesture !== g) return;
            g.queued = false;
            this.twoFingers();
          });
        }
        return;
      }
      if (g.kind === 'tap') {
        if (distance(p, g.start) < 7) return;
        const hold = e.timeStamp - g.at >= 320;
        if (g.local || this.isViewOnly() || !g.pos || (this.scale > 1 && this.mode === 'touch' && !hold)) {
          g.kind = 'pan';
        } else if (hold || this.mode === 'touch') {
          g.kind = 'drag';
          this.pointer(g.pos, 'left', 'down');
        } else g.kind = 'move';
      }
      if (g.kind === 'pan') return this.zoomBy(1, prev, p);
      if (this.mode === 'touch') return this.pointer(this.point(p, true));
      const b = this.bounds();
      if (!b.w || !b.h) return;
      const pos = {
        x: clamp(g.pos.x + (p.x - g.start.x) / b.w, 0, 1),
        y: clamp(g.pos.y + (p.y - g.start.y) / b.h, 0, 1)
      };
      // Keep a relative trackpad cursor visible at the edges while zoomed.
      if (this.scale > 1) {
        const cx = (pos.x - 0.5) * b.w + this.panX;
        const cy = (pos.y - 0.5) * b.h + this.panY;
        this.panX += clamp(cx, -b.width / 2, b.width / 2) - cx;
        this.panY += clamp(cy, -b.height / 2, b.height / 2) - cy;
        this.transform();
      }
      this.pointer(pos);
    }

    twoFingers() {
      const [a, b] = this.touches.values();
      const g = this.gesture;
      const mid = center(a, b);
      const gap = distance(a, b);
      if (g.kind === 'pair') {
        const translation = distance(mid, g.mid);
        const spread = Math.abs(gap - g.gap);
        if (spread < 9 && translation < 8) return;
        // Lock the gesture until both fingers lift. A pinch must never emit
        // remote wheel events halfway through a zoom.
        if (spread > translation * 1.4 || g.local || this.isViewOnly()) g.kind = 'zoom';
        else {
          g.kind = 'scroll';
          this.pointer(this.mode === 'trackpad' ? this.cursor : this.point(g.mid, true));
        }
      }
      if (g.kind === 'zoom') {
        this.zoomBy(Math.max(1, gap) / Math.max(1, g.gap), g.mid, mid);
      } else {
        g.dx += mid.x - g.mid.x;
        g.dy += mid.y - g.mid.y;
        const x = Math.trunc(g.dx / 24), y = Math.trunc(g.dy / 24);
        if (x || y) {
          this.input({ type: 'wheel', dx: -120 * x, dy: 120 * y });
          g.dx -= x * 24;
          g.dy -= y * 24;
        }
      }
      g.mid = mid;
      g.gap = gap;
    }

    up(e) {
      if (e.pointerType !== 'touch') {
        if (this.mouse?.id !== e.pointerId) return;
        const { button } = this.mouse;
        this.mouse = null;
        this.pointer(this.point({ x: e.clientX, y: e.clientY }, true) || this.cursor, button, 'up');
        return;
      }
      if (!this.touches.has(e.pointerId)) return;
      const g = this.gesture;
      if (g.queued) this.twoFingers();
      this.touches.delete(e.pointerId);
      this.gesture = this.touches.size ? { kind: 'ignore' } : null;
      if (g.local) return;
      if (g.kind === 'drag') this.pointer(this.cursor, 'left', 'up');
      if (g.kind === 'tap') this.pointer(g.pos, e.timeStamp - g.at >= 520 ? 'right' : 'left', 'click');
      if (g.kind === 'pair' && g.canClick && e.timeStamp - g.at <= 450)
        this.pointer(this.mode === 'trackpad' ? this.cursor : this.point(g.mid), 'right', 'click');
    }
  }

  root.WaterTubeNativePeer = WaterTubeNativePeer;
  root.WaterTubeTouch = WaterTubeTouch;
})(typeof window === 'undefined' ? globalThis : window);
