(function (global) {
  'use strict';

  const ALPHABET = 'abcdefghijklmnopqrstuvwxyz234567';
  const ID_RE = /^[a-z2-7]{12}$/;
  const CHUNK_SIZE = 16384;
  const MAX_FILE_SIZE = 8 * Math.pow(2, 30); // 8 GiB
  const DC_LABEL = 'ultra-file-v1';

  // Pure-JS streaming SHA-256 (zero external deps, identical output to Ultra File Web/Desktop)
  const K = new Uint32Array([
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
  ]);

  class StreamingSha256 {
    constructor() {
      this.h = new Uint32Array([
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
        0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19
      ]);
      this.buf = new Uint8Array(64);
      this.bufLen = 0;
      this.totalBytes = 0;
      this.w = new Uint32Array(64);
    }

    _compress(block, offset) {
      const w = this.w;
      for (let i = 0; i < 16; i++) {
        const j = offset + i * 4;
        w[i] = ((block[j] << 24) | (block[j + 1] << 16) | (block[j + 2] << 8) | block[j + 3]) >>> 0;
      }
      for (let i = 16; i < 64; i++) {
        const w15 = w[i - 15];
        const w2 = w[i - 2];
        const s0 = ((w15 >>> 7) | (w15 << 25)) ^ ((w15 >>> 18) | (w15 << 14)) ^ (w15 >>> 3);
        const s1 = ((w2 >>> 17) | (w2 << 15)) ^ ((w2 >>> 19) | (w2 << 13)) ^ (w2 >>> 10);
        w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
      }
      let a = this.h[0], b = this.h[1], c = this.h[2], d = this.h[3];
      let e = this.h[4], f = this.h[5], g = this.h[6], hh = this.h[7];
      for (let i = 0; i < 64; i++) {
        const S1 = ((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7));
        const ch = (e & f) ^ (~e & g);
        const temp1 = (hh + S1 + ch + K[i] + w[i]) >>> 0;
        const S0 = ((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10));
        const maj = (a & b) ^ (a & c) ^ (b & c);
        const temp2 = (S0 + maj) >>> 0;
        hh = g; g = f; f = e; e = (d + temp1) >>> 0;
        d = c; c = b; b = a; a = (temp1 + temp2) >>> 0;
      }
      this.h[0] = (this.h[0] + a) >>> 0;
      this.h[1] = (this.h[1] + b) >>> 0;
      this.h[2] = (this.h[2] + c) >>> 0;
      this.h[3] = (this.h[3] + d) >>> 0;
      this.h[4] = (this.h[4] + e) >>> 0;
      this.h[5] = (this.h[5] + f) >>> 0;
      this.h[6] = (this.h[6] + g) >>> 0;
      this.h[7] = (this.h[7] + hh) >>> 0;
    }

    update(bytes) {
      let off = 0;
      let len = bytes.length;
      this.totalBytes += len;
      if (this.bufLen > 0) {
        const take = Math.min(64 - this.bufLen, len);
        this.buf.set(bytes.subarray(0, take), this.bufLen);
        this.bufLen += take;
        off += take;
        len -= take;
        if (this.bufLen === 64) {
          this._compress(this.buf, 0);
          this.bufLen = 0;
        }
      }
      while (len >= 64) {
        this._compress(bytes, off);
        off += 64;
        len -= 64;
      }
      if (len > 0) {
        this.buf.set(bytes.subarray(off, off + len), 0);
        this.bufLen = len;
      }
      return this;
    }

    hex() {
      const bitLen = this.totalBytes * 8;
      const hi = Math.floor(bitLen / 0x100000000) >>> 0;
      const lo = bitLen >>> 0;
      const pad = new Uint8Array(this.bufLen < 56 ? 64 - this.bufLen : 128 - this.bufLen);
      pad[0] = 0x80;
      const dv = new DataView(pad.buffer);
      dv.setUint32(pad.length - 8, hi, false);
      dv.setUint32(pad.length - 4, lo, false);
      const clone = new StreamingSha256();
      clone.h.set(this.h);
      clone.buf.set(this.buf);
      clone.bufLen = this.bufLen;
      clone.totalBytes = this.totalBytes;
      clone.update(pad);
      let out = '';
      for (let i = 0; i < 8; i++) {
        out += clone.h[i].toString(16).padStart(8, '0');
      }
      return out;
    }
  }

  function randomCode() {
    const arr = new Uint8Array(12);
    crypto.getRandomValues(arr);
    let out = '';
    for (let i = 0; i < 12; i++) out += ALPHABET[arr[i] & 31];
    return out;
  }

  function udpSDP(value) {
    return {
      type: value.type,
      sdp: value.sdp
        .split('\r\n')
        .filter((line) => !line.startsWith('a=candidate:') || /^a=candidate:\S+ \d+ udp /i.test(line))
        .join('\r\n')
    };
  }

  function sizeText(n) {
    if (n >= 1048576) return (n / 1048576).toFixed(1) + ' MiB';
    if (n >= 1024) return (n / 1024).toFixed(1) + ' KiB';
    return n + ' B';
  }

  class UltraFileSession {
    constructor(opts) {
      this.file = opts.file || null;
      this.peerCode = String(opts.peerCode || '').toLowerCase().replace(/[\s-]/g, '');
      this.cb = opts.callbacks || {};
      this.iceServers = Array.isArray(opts.iceServers) && opts.iceServers.length
        ? opts.iceServers
        : [{ urls: 'stun:stun.cloudflare.com:3478' }];
      this.code = randomCode();
      this.peer = this.file ? `ultrafile-${this.peerCode}` : '';
      this.id = this.file ? randomCode() : '';
      this.phase = 'signaling';
      this.total = 0;
      this.written = 0;
      this.name = '';
      this.queue = Promise.resolve();
      this.queueBytes = 0;
      this.timer = 0;
      this.heartbeat = 0;
      this.ready = false;
      this.closed = false;
      this.chunks = [];
      this.sink = null;
      this.ws = null;
      this.pc = null;
      this.dc = null;
      this.hash = null;
      this.digest = '';
    }

    start() {
      if (this.file) {
        if (!ID_RE.test(this.peerCode)) throw new Error('请输入对方的 12 位配对码');
        if (this.file.size > MAX_FILE_SIZE) throw new Error('单文件最大支持 8 GiB');
      }
      const wsUrl =
        'wss://0.peerjs.com/peerjs?' +
        new URLSearchParams({
          key: 'peerjs',
          id: 'ultrafile-' + this.code,
          token: randomCode(),
          version: '1.5.5'
        });
      this.ws = new WebSocket(wsUrl);
      this._timeout(20000, '连接 Ultra File 配对服务超时');
      this.ws.onopen = () => {
        this.heartbeat = setInterval(() => {
          if (this.ws && this.ws.readyState === 1) {
            this.ws.send(JSON.stringify({ type: 'HEARTBEAT' }));
          }
        }, 5000);
      };
      this.ws.onmessage = (e) => {
        let msg;
        try { msg = JSON.parse(e.data); } catch { return; }
        this.queue = this.queue.then(() => this._onSignal(msg)).catch((err) => this._fail(err));
      };
      this.ws.onclose = () => {
        if (!this.ready && !this.closed) this._fail(new Error('Ultra File 配对服务已断开'));
      };
      this.ws.onerror = () => {
        if (!this.ready) this._fail(new Error('无法连接 Ultra File 配对服务'));
      };
    }

    _status(msg) {
      if (this.cb.onStatus) this.cb.onStatus(msg);
    }

    _progress() {
      if (this.cb.onProgress) {
        this.cb.onProgress({ written: this.written, total: this.total, pct: this.total ? Math.round((this.written / this.total) * 100) : 100 });
      }
    }

    _timeout(ms, msg) {
      clearTimeout(this.timer);
      this.timer = setTimeout(() => this._fail(new Error(msg)), ms);
    }

    async _onSignal(m) {
      if (this.closed) return;
      const p = m.payload || {};
      if (m.type === 'OPEN') {
        clearTimeout(this.timer);
        if (!this.file) {
          this.phase = 'waiting';
          if (this.cb.onCodeReady) {
            this.cb.onCodeReady({
              code: this.code,
              formatted: this.code.match(/.{4}/g).join(' '),
              shareUrl: `https://watertube-bilibili.github.io/ultra-file/#to=${this.code}`
            });
          }
          this._status('等待发送方输入 12 位配对码连接…');
          return;
        }
        this._makePeer();
        this._bindDc(this.pc.createDataChannel(DC_LABEL, { ordered: true }));
        await this._describe(await this.pc.createOffer(), 'OFFER');
      } else if (m.type === 'OFFER' && !this.file && !this.pc && p.label === DC_LABEL && /^ultrafile-[a-z2-7]{12}$/.test(m.src) && p.connectionId) {
        this.peer = m.src;
        this.id = p.connectionId;
        this._makePeer();
        this.pc.ondatachannel = (e) => {
          if (e.channel.label === DC_LABEL) this._bindDc(e.channel);
          else e.channel.close();
        };
        await this.pc.setRemoteDescription(udpSDP(p.sdp));
        await this._describe(await this.pc.createAnswer(), 'ANSWER');
      } else if (m.type === 'ANSWER' && this.pc && m.src === this.peer && this.id === p.connectionId && !this.pc.remoteDescription) {
        await this.pc.setRemoteDescription(udpSDP(p.sdp));
      } else if (m.type === 'CANDIDATE' && m.src === this.peer && p.connectionId === this.id && this.pc && this.pc.remoteDescription && / udp /i.test((p.candidate && p.candidate.candidate) || '')) {
        await this.pc.addIceCandidate(p.candidate);
      } else if (['EXPIRE', 'ID-TAKEN', 'ERROR', 'INVALID-KEY'].includes(m.type)) {
        throw new Error('配对码不可用或接收方不在线');
      }
    }

    _makePeer() {
      this.pc = new RTCPeerConnection({ iceServers: this.iceServers });
      this._status('正在建立 Ultra File UDP P2P 直连…');
      this._timeout(35000, 'UDP 直连超时，请检查双方网络状态');
      this.pc.onconnectionstatechange = () => {
        if (this.pc && this.pc.connectionState === 'failed') {
          this._fail(new Error('UDP 连接失败'));
        }
      };
    }

    async _describe(desc, type) {
      await this.pc.setLocalDescription(desc);
      if (this.pc.iceGatheringState !== 'complete') {
        await new Promise((resolve) => {
          const pc = this.pc;
          const done = () => {
            clearTimeout(w);
            pc.removeEventListener('icegatheringstatechange', onChg);
            resolve();
          };
          const onChg = () => { if (pc.iceGatheringState === 'complete') done(); };
          const w = setTimeout(done, 4500);
          pc.addEventListener('icegatheringstatechange', onChg);
          onChg();
        });
      }
      if (this.closed) return;
      this.ws.send(JSON.stringify({
        type,
        dst: this.peer,
        payload: {
          type: 'data',
          connectionId: this.id,
          label: DC_LABEL,
          serialization: 'raw',
          reliable: true,
          sdp: udpSDP(this.pc.localDescription)
        }
      }));
    }

    _bindDc(dc) {
      this.dc = dc;
      dc.binaryType = 'arraybuffer';
      dc.bufferedAmountLowThreshold = 128 * 1024;
      dc.onopen = () => {
        if (this.closed) return;
        clearTimeout(this.timer);
        this.ready = true;
        if (this.file) {
          this.phase = 'offered';
          this.total = this.file.size;
          this._control({ type: 'offer', name: this.file.name, size: this.total });
          this._status('已连接，等待对方确认接收…');
        } else {
          this.phase = 'connected';
          this._status('已配对，等待对方文件信息…');
        }
      };
      dc.onmessage = (e) => {
        const bytes = e.data instanceof ArrayBuffer ? e.data.byteLength : 0;
        this.queueBytes += bytes;
        if (this.queueBytes > 12 * 1024 * 1024) {
          this._fail(new Error('接收端磁盘写入过慢'));
          return;
        }
        this.queue = this.queue
          .then(async () => {
            if (this.closed) return;
            if (typeof e.data === 'string') {
              await this._onControl(JSON.parse(e.data));
            } else {
              await this._receiveChunk(e.data);
            }
          })
          .finally(() => { this.queueBytes -= bytes; })
          .catch((err) => this._fail(err));
      };
      dc.onclose = () => {
        if (!this.closed && this.phase !== 'complete') this._fail(new Error('对方已断开直传连接'));
      };
    }

    _control(obj) {
      if (this.dc && this.dc.readyState === 'open') this.dc.send(JSON.stringify(obj));
    }

    async _onControl(m) {
      if (m.type === 'offer' && this.phase === 'connected') {
        this.phase = 'incoming';
        this.total = Number(m.size || 0);
        this.name = String(m.name || 'file').split(/[/\\]/).pop().replace(/[\x00-\x1f<>:"|?*]/g, '_') || 'file';
        if (this.cb.onIncomingOffer) {
          this.cb.onIncomingOffer({ name: this.name, size: this.total, sizeText: sizeText(this.total) });
        }
        this._status(`收到文件请求：${this.name} (${sizeText(this.total)})`);
      } else if (m.type === 'accept' && this.phase === 'offered') {
        this.phase = 'sending';
        await this._sendChunks();
      } else if (m.type === 'finish' && this.phase === 'receiving') {
        const localHex = this.hash.hex();
        if (this.written !== this.total || localHex !== m.hash) {
          throw new Error('文件 SHA-256 校验失败，请重试');
        }
        if (this.sink) {
          await this.sink.close();
          this.sink = null;
        } else {
          const blob = new Blob(this.chunks);
          this.chunks = [];
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = this.name;
          a.click();
          setTimeout(() => URL.revokeObjectURL(url), 10000);
        }
        this.phase = 'complete';
        this._control({ type: 'ack', hash: m.hash });
        this._status(`接收完成：${this.name}（SHA-256 校验通过）`);
        if (this.cb.onComplete) this.cb.onComplete({ direction: 'receive', name: this.name, sha256: localHex });
        setTimeout(() => this.close(), 1500);
      } else if (m.type === 'ack' && this.phase === 'confirming' && m.hash === this.digest) {
        this.phase = 'complete';
        this._status(`发送完成：对方已完成 SHA-256 校验`);
        if (this.cb.onComplete) this.cb.onComplete({ direction: 'send', name: this.file.name, sha256: this.digest });
        this.close();
      } else if (m.type === 'cancel') {
        this._fail(new Error('对方取消了本次直传'));
      }
    }

    async accept() {
      if (this.phase !== 'incoming') return;
      if (global.showSaveFilePicker && this.total > 32 * 1048576) {
        const dest = await global.showSaveFilePicker({ suggestedName: this.name });
        if (this.closed) return;
        this.sink = await dest.createWritable();
      } else if (this.total > 128 * 1048576) {
        throw new Error('当前浏览器限制内存接收上限 128 MiB，大文件请用桌面端');
      }
      this.hash = new StreamingSha256();
      this.phase = 'receiving';
      this._control({ type: 'accept' });
      this._status(`正在接收 ${this.name}…`);
      this._progress();
    }

    reject() {
      this._control({ type: 'cancel' });
      this.close();
      this._status('已拒收该文件');
    }

    async _receiveChunk(buf) {
      if (this.phase !== 'receiving' || !(buf instanceof ArrayBuffer)) throw new Error('无效文件分片');
      if (this.sink) await this.sink.write(buf);
      else this.chunks.push(buf);
      this.hash.update(new Uint8Array(buf));
      this.written += buf.byteLength;
      this._progress();
    }

    async _sendChunks() {
      this._status(`正在直传发送 ${this.file.name}…`);
      const hash = new StreamingSha256();
      while (this.written < this.file.size) {
        if (this.closed) return;
        if (this.dc.bufferedAmount > 512 * 1024) {
          await new Promise((resolve) => {
            const onLow = () => {
              this.dc.removeEventListener('bufferedamountlow', onLow);
              resolve();
            };
            this.dc.addEventListener('bufferedamountlow', onLow, { once: true });
            setTimeout(onLow, 300);
          });
        }
        const buf = await this.file.slice(this.written, this.written + CHUNK_SIZE).arrayBuffer();
        if (this.closed) return;
        this.dc.send(buf);
        hash.update(new Uint8Array(buf));
        this.written += buf.byteLength;
        this._progress();
      }
      this.digest = hash.hex();
      this.phase = 'confirming';
      this._control({ type: 'finish', hash: this.digest });
      this._status('已发完所有分片，等待对方校验 SHA-256…');
    }

    _fail(err) {
      if (this.closed || this.phase === 'complete') return;
      this._status(err.message || String(err));
      this.close();
    }

    close() {
      if (this.closed) return;
      this.closed = true;
      clearInterval(this.heartbeat);
      clearTimeout(this.timer);
      if (this.sink) this.sink.abort().catch(() => {});
      this.chunks = [];
      try { if (this.dc) this.dc.close(); } catch {}
      try { if (this.pc) this.pc.close(); } catch {}
      try { if (this.ws) this.ws.close(); } catch {}
      if (this.cb.onClose) this.cb.onClose();
    }
  }

  global.WaterTubeUltraFile = {
    UltraFileSession,
    StreamingSha256,
    isValidCode: (s) => ID_RE.test(String(s || '').toLowerCase().replace(/[\s-]/g, '')),
    sizeText
  };
})(window);
