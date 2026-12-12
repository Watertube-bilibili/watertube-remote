const crypto = require('crypto');
const EventEmitter = require('events');

const GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';

class TinyWebSocket extends EventEmitter {
  constructor(socket) {
    super();
    this.socket = socket;
    this.readyState = 1; // OPEN
    this._buf = Buffer.alloc(0);
    this._fragments = [];
    this._fragmentOpcode = 0;
    this._fragmentBytes = 0;
    this.maxMessageBytes = 128 * 1024;
    this.allowBinary = false;

    socket.on('data', (chunk) => this._onData(chunk));
    socket.on('close', () => {
      if (this.readyState !== 3) {
        this.readyState = 3;
        this.emit('close', 1006, '');
      }
    });
    socket.on('end', () => socket.end());
    socket.on('error', () => socket.destroy());
  }

  _onData(chunk) {
    this._buf = Buffer.concat([this._buf, chunk]);
    while (this.readyState === 1 && this._buf.length >= 2) {
      const b0 = this._buf[0];
      const b1 = this._buf[1];
      const fin = (b0 & 0x80) !== 0;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      if (!masked || (b0 & 0x70) || ![0, 1, 2, 8, 9, 10].includes(opcode)) return this.close(1002);
      if (opcode === 2 && !this.allowBinary) return this.close(1003);
      if (opcode < 8 && (opcode === 0) !== Boolean(this._fragmentOpcode)) return this.close(1002);
      let len = b1 & 0x7f;
      let offset = 2;

      if (len === 126) {
        if (this._buf.length < 4) return;
        len = this._buf.readUInt16BE(2);
        offset = 4;
      } else if (len === 127) {
        if (this._buf.length < 10) return;
        const hi = this._buf.readUInt32BE(2);
        const lo = this._buf.readUInt32BE(6);
        len = hi * 0x100000000 + lo;
        offset = 10;
      }

      if (opcode >= 8 && (!fin || len > 125)) return this.close(1002);
      if (len + this._fragmentBytes > this.maxMessageBytes || this._fragments.length >= 1024) {
        return this.close(1009);
      }
      const start = offset + 4;
      if (this._buf.length < start + len) return;
      const payload = Buffer.from(this._buf.subarray(start, start + len));
      for (let i = 0; i < len; i++) payload[i] ^= this._buf[offset + (i & 3)];
      this._buf = this._buf.subarray(start + len);
      this._handleFrame(fin, opcode, payload);
    }
  }

  _handleFrame(fin, opcode, payload) {
    if (opcode === 0x8) {
      // CLOSE
      let code = 1000;
      let reason = '';
      if (payload.length >= 2) {
        code = payload.readUInt16BE(0);
        reason = payload.subarray(2).toString('utf8');
      }
      this.close(code, reason);
      return;
    }
    if (opcode === 0x9) {
      // PING -> PONG
      this._sendFrame(0xA, payload);
      return;
    }
    if (opcode === 0xA) {
      this.emit('pong', payload);
      return;
    }

    if (opcode === 0x0) {
      // Continuation
      this._fragments.push(payload);
      this._fragmentBytes += payload.length;
      if (fin) {
        const full = Buffer.concat(this._fragments);
        const origOpcode = this._fragmentOpcode;
        this._fragments = [];
        this._fragmentOpcode = 0;
        this._fragmentBytes = 0;
        this._emitMessage(origOpcode, full);
      }
      return;
    }

    if (!fin) {
      this._fragmentOpcode = opcode;
      this._fragments = [payload];
      this._fragmentBytes = payload.length;
      return;
    }

    this._emitMessage(opcode, payload);
  }

  _emitMessage(opcode, payload) {
    if (opcode === 0x1) {
      this.emit('message', payload.toString('utf8'), false);
    } else if (opcode === 0x2) {
      this.emit('message', payload, true);
    }
  }

  _sendFrame(opcode, data) {
    if (this.readyState !== 1 || this.socket.destroyed) return;
    if (this.socket.writableLength > 4 * 1024 * 1024) {
      this.socket.destroy();
      return;
    }
    const payload = Buffer.isBuffer(data) ? data : Buffer.from(String(data), 'utf8');
    const len = payload.length;
    let header;
    if (len < 126) {
      header = Buffer.alloc(2);
      header[0] = 0x80 | opcode;
      header[1] = len;
    } else if (len < 65536) {
      header = Buffer.alloc(4);
      header[0] = 0x80 | opcode;
      header[1] = 126;
      header.writeUInt16BE(len, 2);
    } else {
      header = Buffer.alloc(10);
      header[0] = 0x80 | opcode;
      header[1] = 127;
      header.writeUInt32BE(Math.floor(len / 0x100000000), 2);
      header.writeUInt32BE(len >>> 0, 6);
    }
    try {
      return this.socket.write(Buffer.concat([header, payload]));
    } catch { this.socket.destroy(); }
  }

  send(data) {
    const isBinary = Buffer.isBuffer(data);
    return this._sendFrame(isBinary ? 0x2 : 0x1, data);
  }

  ping(data = Buffer.alloc(0)) {
    this._sendFrame(0x9, data);
  }

  close(code = 1000, reason = '') {
    if (this.readyState >= 2) return;
    const reasonBuf = Buffer.from(reason, 'utf8').subarray(0, 123);
    const payload = Buffer.alloc(2 + reasonBuf.length);
    payload.writeUInt16BE(code, 0);
    reasonBuf.copy(payload, 2);
    this._sendFrame(0x8, payload);
    this.readyState = 3;
    try {
      this.socket.end();
      this.socket.setTimeout(2000, () => this.socket.destroy());
    } catch {}
    this.emit('close', code, reason);
  }
}

class TinyWebSocketServer extends EventEmitter {
  constructor(httpServer, pathMatch = '/ws', allowUpgrade = () => true) {
    super();
    this.paths = new Set(Array.isArray(pathMatch) ? pathMatch : [pathMatch]);
    this.clients = new Set();

    httpServer.on('upgrade', (req, socket, head) => {
      let parsedUrl;
      try { parsedUrl = new URL(req.url || '/', 'http://localhost'); }
      catch { return socket.destroy(); }
      if (!this.paths.has(parsedUrl.pathname)) {
        socket.write('HTTP/1.1 404 Not Found\r\n\r\n');
        socket.destroy();
        return;
      }

      const key = req.headers['sec-websocket-key'];
      if (!/^[A-Za-z0-9+/]{22}==$/.test(key || '') ||
          req.headers.upgrade?.toLowerCase() !== 'websocket' ||
          req.headers['sec-websocket-version'] !== '13' ||
          req.method !== 'GET' || !allowUpgrade(req)) {
        socket.write('HTTP/1.1 400 Bad Request\r\n\r\n');
        socket.destroy();
        return;
      }

      const accept = crypto.createHash('sha1').update(key + GUID).digest('base64');
      const headers = [
        'HTTP/1.1 101 Switching Protocols',
        'Upgrade: websocket',
        'Connection: Upgrade',
        `Sec-WebSocket-Accept: ${accept}`,
        '\r\n'
      ].join('\r\n');

      socket.setNoDelay(true);
      socket.write(headers);

      const ws = new TinyWebSocket(socket);
      this.clients.add(ws);
      ws.on('close', () => this.clients.delete(ws));
      this.emit('connection', ws, req, parsedUrl);
      if (head?.length) ws._onData(head);
    });
  }

  closeAll() {
    for (const ws of this.clients) {
      try { ws.close(1001, 'Server shutting down'); } catch {}
    }
    this.clients.clear();
  }
}

module.exports = { TinyWebSocket, TinyWebSocketServer };
