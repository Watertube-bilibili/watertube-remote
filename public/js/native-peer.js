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
      this.monitor = 0;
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
      if (packet.sessionId !== this.sessionId || packet.type !== 'native-meta') return;
      const msg = packet.payload;
      if (msg?.type === 'denied') return this.fail('对方拒绝了请求，或连接密码错误。');
      if (!this.approved && msg?.type === 'approved') {
        clearTimeout(this.timeout);
        this.approved = true;
        this.canControl = msg.control === true;
        if (!this.canControl) this.viewOnly = true;
        this.heartbeat = setInterval(() => {
          this.send('native-meta', { type: 'ping', ts: Date.now() });
          this.updateRoute();
        }, 3000);
        this.cb.onStatus?.('approved');
        this.cb.onApproved?.({ control: this.canControl });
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
      const start = 5 + bytes[4];
      if (!width || !height || start >= bytes.length || this.decoder.decode(bytes.subarray(5, start)) !== this.sessionId)
        throw new Error('Invalid frame');
      // An initial frame can race the authorization on the other SCTP stream.
      // Acknowledge it to avoid stalling the host, but only display after consent.
      if (this.approved) await this.cb.onFrame?.(bytes.subarray(start), width, height);
      if (!this.closed && this.frames.readyState === 'open') this.frames.send(new Uint8Array([0]));
    }

    send(type, payload) {
      if (this.closed || this.control?.readyState !== 'open') return false;
      if (type === 'native-input') {
        if (!this.approved || ((!this.canControl || this.viewOnly) &&
            !['monitor', 'stream-config'].includes(payload.type))) return false;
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
        if (!this.send('native-input', { type: 'monitor', monitor })) return false;
        this.monitor = monitor;
      }
      const target = quality === 'unlimited' ? 144 : Math.max(15, Math.min(144, Math.round(Number(fps) || 60)));
      return this.send('native-input', { type: 'stream-config', quality, fps: target });
    }

    setViewOnly(on) {
      if (on && !this.viewOnly) this.sendInput({ type: 'releaseAll' });
      this.viewOnly = !!on || (this.approved && !this.canControl);
    }

    sendInput(input) {
      if (this.closed || !this.approved || !this.canControl || this.viewOnly || !input) return false;
      if (!['move', 'mouse', 'wheel', 'key', 'releaseAll'].includes(input.type)) return false;
      if (input.type === 'move' && this.control.bufferedAmount > 65536) return false;
      return this.send('native-input', { ...input, monitor: this.monitor });
    }

    fail(message) {
      if (this.closed) return;
      this.close('failed', message);
      this.cb.onError?.(message);
    }

    close(state = 'closed', message) {
      if (this.closed) return;
      this.closed = true;
      clearTimeout(this.timeout);
      clearTimeout(this.disconnectTimer);
      clearInterval(this.heartbeat);
      this.approved = this.canControl = false;
      this.pin = '';
      this.iceServers = this.pendingIce = [];
      this.partial = null;
      for (const item of [this.control, this.frames, this.pc]) {
        try { item?.close(); } catch { /* already closed */ }
      }
      this.cb.onStatus?.(state, message);
    }
  }

  root.WaterTubeNativePeer = WaterTubeNativePeer;
})(typeof window === 'undefined' ? globalThis : window);
