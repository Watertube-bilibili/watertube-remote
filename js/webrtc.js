(function (global) {
  'use strict';

  const DEFAULT_ICE_SERVERS = [
    { urls: 'stun:stun.cloudflare.com:3478' },
    { urls: 'stun:stun.l.google.com:19302' }
  ];

  const QUALITY_PRESETS = {
    unlimited: { label: '不限制', width: null, height: null },
    native: { label: '原画', width: null, height: null },
    '1080p': { label: '1080P', width: 1920, height: 1080 },
    '720p': { label: '720P', width: 1280, height: 720 },
    '540p': { label: '540P', width: 960, height: 540 }
  };

  class WaterTubeRTC {
    constructor(callbacks) {
      this.cb = callbacks || {};
      this.ws = null;
      this.peerId = null;
      this.pc = null;
      this.sessionId = null;
      this.role = null; // 'host' | 'controller'
      this.isLoopbackSession = false;
      this.localStream = null;
      this.remoteStream = null;
      this.channels = { mouseFast: null, events: null, bulk: null };
      this.statsTimer = null;
      this._lastStats = { bytes: 0, ts: 0 };
      this._iceServers = DEFAULT_ICE_SERVERS;
      this._pendingIce = [];
      this._quality = 'native';
      this._fps = 60;
      this._bitrateKbps = 'auto';
      this._incomingTransfers = new Map();
      this.relayChain = [];
      this.allowRelay = true;
      this.nativeSession = false;
      this._nativeBytes = 0;
      this._nativeFrames = 0;
      this._nativeStatsTimer = null;
    }

    setIceServers(list) {
      this._iceServers = Array.isArray(list) && list.length > 0 ? list : DEFAULT_ICE_SERVERS;
    }

    connectSignaling(wsUrl, token) {
      if (this.ws) {
        try { this.ws.close(); } catch {}
        this.ws = null;
      }
      let finalUrl;
      try {
        const base = window.location.protocol === 'file:' ? 'ws://127.0.0.1:8787/' : window.location.href;
        const urlObj = new URL(wsUrl, base);
        if (token) urlObj.searchParams.set('token', token);
        finalUrl = urlObj.toString();
      } catch {
        if (this.cb.onSignalState) this.cb.onSignalState('error');
        if (this.cb.onToast) this.cb.onToast('信令地址格式无效，请检查 ws:// 或 wss://');
        return;
      }

      const ws = new WebSocket(finalUrl);
      this.ws = ws;

      ws.addEventListener('open', () => {
        if (this.cb.onSignalState) this.cb.onSignalState('connected');
      });
      ws.addEventListener('close', () => {
        if (this.cb.onSignalState) this.cb.onSignalState('disconnected');
      });
      ws.addEventListener('error', () => {
        if (this.cb.onSignalState) this.cb.onSignalState('error');
      });
      ws.addEventListener('message', (ev) => {
        let msg;
        try { msg = JSON.parse(ev.data); } catch { return; }
        this._handleSignalingMessage(msg);
      });
    }

    sendSignal(obj) {
      if (this.ws && this.ws.readyState === WebSocket.OPEN) {
        this.ws.send(JSON.stringify(obj));
      }
    }

    _handleSignalingMessage(msg) {
      switch (msg.type) {
        case 'welcome':
          this.peerId = msg.peerId;
          if (this.cb.onWelcome) this.cb.onWelcome(msg);
          break;
        case 'host-registered':
          if (this.cb.onHostRegistered) this.cb.onHostRegistered(msg);
          break;
        case 'peers-list':
          if (this.cb.onPeersList) this.cb.onPeersList(msg.peers || []);
          break;
        case 'connect-rejected':
          if (this.cb.onConnectRejected) this.cb.onConnectRejected(msg.reason || '连接被拒绝');
          break;
        case 'connect-accepted':
          this._startControllerSession(msg);
          break;
        case 'incoming-session':
          this._startHostSession(msg);
          break;
        case 'signal':
          this._handlePeerSignal(msg.payload);
          break;
        case 'native-frame':
          if (msg.payload && this.nativeSession) {
            this._nativeFrames += 1;
            if (msg.payload.jpegBase64) this._nativeBytes += Math.round(msg.payload.jpegBase64.length * 0.75);
            if (this.cb.onNativeFrame) this.cb.onNativeFrame(msg.payload);
          }
          break;
        case 'native-meta':
          if (msg.payload && msg.payload.monitors && this.cb.onNativeMonitors) {
            this.cb.onNativeMonitors(msg.payload.monitors);
          }
          break;
        case 'native-bulk':
          if (msg.payload && this.cb.onControllerBulkMessage) {
            this.cb.onControllerBulkMessage(msg.payload);
          }
          break;
        case 'session-ended':
          this.endSession(false);
          if (this.cb.onToast) this.cb.onToast('远控会话已结束');
          break;
        case 'relay-offer':
          if (this.cb.onRelayOffer) this.cb.onRelayOffer(msg);
          break;
        case 'relay-sent':
          if (this.cb.onRelaySent) this.cb.onRelaySent(msg);
          break;
        case 'relay-baton-created':
          if (this.cb.onRelayBatonCreated) this.cb.onRelayBatonCreated(msg);
          break;
        case 'relay-handed-off':
          this.endSession(false, { skipHostRestore: true });
          if (this.cb.onRelayHandedOff) this.cb.onRelayHandedOff(msg);
          break;
        case 'relay-declined':
          if (this.cb.onRelayDeclined) this.cb.onRelayDeclined(msg);
          break;
        case 'relay-error':
          if (this.cb.onToast) this.cb.onToast(msg.error || '接力远控操作失败');
          break;
        case 'host-shell-data':
          this.sendBulk({ type: 'shell-data', sessionId: msg.sessionId, data: msg.data });
          break;
        case 'host-shell-exit':
          this.sendBulk({ type: 'shell-exit', sessionId: msg.sessionId, code: msg.code });
          break;
        case 'host-tunnel-data':
          this.sendBulk({ type: 'tunnel-data', connId: msg.connId, dataBase64: msg.dataBase64 });
          break;
        case 'host-tunnel-close':
          this.sendBulk({ type: 'tunnel-close', connId: msg.connId, error: msg.error });
          break;
        case 'ctrl-tunnel-open':
          this.sendBulk({
            type: 'tunnel-open',
            connId: msg.connId,
            host: msg.targetHost,
            port: msg.targetPort
          });
          break;
        case 'ctrl-tunnel-data':
          this.sendBulk({ type: 'tunnel-data', connId: msg.connId, dataBase64: msg.dataBase64 });
          break;
        case 'ctrl-tunnel-close':
          this.sendBulk({ type: 'tunnel-close', connId: msg.connId });
          break;
        case 'ctrl-tunnel-started':
        case 'ctrl-tunnel-error':
          if (this.cb.onTunnelStatus) this.cb.onTunnelStatus(msg);
          break;
      }
    }

    async startLocalCapture() {
      if (!navigator.mediaDevices || !navigator.mediaDevices.getDisplayMedia) {
        throw new Error('当前浏览器环境不支持桌面画面采集');
      }
      if (this.localStream) {
        for (const t of this.localStream.getTracks()) t.stop();
      }
      this.localStream = await navigator.mediaDevices.getDisplayMedia({
        video: {
          frameRate: { ideal: 60, max: 144 },
          cursor: 'always'
        },
        audio: true
      });
      const vTrack = this.localStream.getVideoTracks()[0];
      if (vTrack) {
        vTrack.contentHint = 'detail';
        vTrack.addEventListener('ended', () => {
          this.localStream = null;
          if (this.cb.onCaptureState) this.cb.onCaptureState(false);
        });
      }
      if (this.cb.onCaptureState) this.cb.onCaptureState(true);
      return this.localStream;
    }

    _createPeerConnection() {
      if (this.pc) {
        try { this.pc.close(); } catch {}
      }
      this._pendingIce = [];
      const pc = new RTCPeerConnection({ iceServers: this._iceServers });
      this.pc = pc;

      pc.onicecandidate = (ev) => {
        if (ev.candidate && this.sessionId) {
          this.sendSignal({
            type: 'signal',
            sessionId: this.sessionId,
            payload: { type: 'ice', candidate: ev.candidate }
          });
        }
      };

      pc.ontrack = (ev) => {
        if (!this.remoteStream) {
          this.remoteStream = new MediaStream();
        }
        this.remoteStream.addTrack(ev.track);
        if (this.cb.onRemoteStream) this.cb.onRemoteStream(this.remoteStream);
      };

      pc.onconnectionstatechange = () => {
        if (pc.connectionState === 'failed' || pc.connectionState === 'closed') {
          if (this.sessionId && pc.connectionState === 'failed') {
            if (this.cb.onToast) this.cb.onToast('P2P 连接中断，请检查网络或配置 TURN 节点');
          }
        }
      };

      this._startStatsLoop();
      return pc;
    }

    _bindDataChannel(dc, kind) {
      this.channels[kind] = dc;
      dc.binaryType = 'arraybuffer';
      if (kind === 'bulk') {
        dc.bufferedAmountLowThreshold = 65536;
      }
      dc.onopen = () => {
        if (kind === 'events' && this.cb.onChannelReady) this.cb.onChannelReady();
      };
      dc.onmessage = (ev) => {
        let msg;
        try { msg = JSON.parse(ev.data); } catch { return; }
        this._handleDataMessage(kind, msg);
      };
    }

    async _startControllerSession(info) {
      this.role = 'controller';
      this.sessionId = info.sessionId;
      this.isLoopbackSession = Boolean(info.isLoopback);
      this.relayChain = Array.isArray(info.relayChain) ? info.relayChain : [];
      this.allowRelay = info.allowRelay !== false;
      this.nativeSession = info.clientType === 'native-win32';
      this.remoteStream = new MediaStream();

      if (this.nativeSession) {
        this._nativeBytes = 0;
        this._nativeFrames = 0;
        if (this._nativeStatsTimer) clearInterval(this._nativeStatsTimer);
        this._nativeStatsTimer = setInterval(() => {
          if (!this.cb.onStats) return;
          const mbps = ((this._nativeBytes * 8) / 1000000).toFixed(1);
          this.cb.onStats({ connMode: '原生直通', rttMs: '--', fps: this._nativeFrames, mbps });
          this._nativeBytes = 0;
          this._nativeFrames = 0;
        }, 1000);
        this.sendEvent({ type: 'native-hello', quality: this._quality, fps: this._fps });
      } else {
        const pc = this._createPeerConnection();
        pc.addTransceiver('video', { direction: 'recvonly' });
        pc.addTransceiver('audio', { direction: 'recvonly' });

        this._bindDataChannel(pc.createDataChannel('mouse-fast', { ordered: false, maxRetransmits: 0 }), 'mouseFast');
        this._bindDataChannel(pc.createDataChannel('events', { ordered: true }), 'events');
        this._bindDataChannel(pc.createDataChannel('bulk', { ordered: true }), 'bulk');

        const offer = await pc.createOffer();
        await pc.setLocalDescription(offer);
        this.sendSignal({
          type: 'signal',
          sessionId: this.sessionId,
          payload: { type: 'offer', sdp: pc.localDescription }
        });
      }

      if (this.cb.onSessionStarted) {
        this.cb.onSessionStarted({
          role: 'controller',
          sessionId: this.sessionId,
          targetId: info.targetId || '',
          hostname: info.hostname || info.targetId,
          monitors: info.monitors || [],
          clientType: info.clientType || 'web',
          mode: info.mode || 'desktop',
          isRelayHandoff: Boolean(info.isRelayHandoff),
          relayChain: this.relayChain,
          allowRelay: this.allowRelay
        });
      }
    }

    async _startHostSession(info) {
      if (info.isRelayHandoff && this.pc) {
        this.endSession(false, { skipHostRestore: true, keepLocalStream: true });
      }
      this.role = 'host';
      this.sessionId = info.sessionId;
      this.isLoopbackSession = Boolean(info.isLoopbackPair);
      this.relayChain = Array.isArray(info.relayChain) ? info.relayChain : [];

      const pc = this._createPeerConnection();
      pc.ondatachannel = (ev) => {
        const dc = ev.channel;
        if (dc.label === 'mouse-fast') this._bindDataChannel(dc, 'mouseFast');
        else if (dc.label === 'events') this._bindDataChannel(dc, 'events');
        else if (dc.label === 'bulk') this._bindDataChannel(dc, 'bulk');
      };

      if (info.mode !== 'terminal') {
        if (!this.localStream) {
          try {
            await this.startLocalCapture();
          } catch (err) {
            if (this.cb.onToast) this.cb.onToast('被控端未能捕获桌面画面：' + err.message);
          }
        }
        if (this.localStream) {
          for (const track of this.localStream.getTracks()) {
            pc.addTrack(track, this.localStream);
          }
        }
      }
      if (info.isRelayHandoff && this.cb.onToast) {
        this.cb.onToast(`控制权已无感接力给第 ${this.relayChain.length || 2} 棒`);
      }
    }

    requestRelayHandoff(targetDeviceId, note) {
      if (!this.sessionId || this.role !== 'controller') return false;
      this.sendSignal({ type: 'relay-handoff', sessionId: this.sessionId, targetDeviceId, note: note || '' });
      return true;
    }

    createRelayBaton(note) {
      if (!this.sessionId || this.role !== 'controller') return false;
      this.sendSignal({ type: 'relay-create-baton', sessionId: this.sessionId, note: note || '' });
      return true;
    }

    acceptRelayBaton(batonCode, deviceId, hostname) {
      this.sendSignal({
        type: 'relay-accept',
        batonCode: String(batonCode || '').trim().toUpperCase(),
        deviceId: deviceId || '',
        hostname: hostname || ''
      });
    }

    declineRelayBaton(batonCode) {
      this.sendSignal({
        type: 'relay-decline',
        batonCode: String(batonCode || '').trim().toUpperCase()
      });
    }

    async _handlePeerSignal(payload) {
      if (!payload || !this.pc) return;
      if (payload.type === 'offer') {
        await this.pc.setRemoteDescription(new RTCSessionDescription(payload.sdp));
        for (const c of this._pendingIce) {
          try { await this.pc.addIceCandidate(new RTCIceCandidate(c)); } catch {}
        }
        this._pendingIce = [];
        const answer = await this.pc.createAnswer();
        await this.pc.setLocalDescription(answer);
        this.sendSignal({
          type: 'signal',
          sessionId: this.sessionId,
          payload: { type: 'answer', sdp: this.pc.localDescription }
        });
        await this.applyStreamParameters();
      } else if (payload.type === 'answer') {
        await this.pc.setRemoteDescription(new RTCSessionDescription(payload.sdp));
        for (const c of this._pendingIce) {
          try { await this.pc.addIceCandidate(new RTCIceCandidate(c)); } catch {}
        }
        this._pendingIce = [];
      } else if (payload.type === 'ice') {
        if (this.pc.remoteDescription) {
          try { await this.pc.addIceCandidate(new RTCIceCandidate(payload.candidate)); } catch {}
        } else {
          this._pendingIce.push(payload.candidate);
        }
      }
    }

    sendMouseFast(msg) {
      if (this.nativeSession && this.sessionId) {
        this.sendSignal({ type: 'native-input', sessionId: this.sessionId, payload: msg });
        return;
      }
      const dc = this.channels.mouseFast;
      if (dc && dc.readyState === 'open' && dc.bufferedAmount < 4096) {
        dc.send(JSON.stringify(msg));
      }
    }

    sendEvent(msg) {
      if (this.nativeSession && this.sessionId) {
        this.sendSignal({ type: 'native-input', sessionId: this.sessionId, payload: msg });
        return;
      }
      const dc = this.channels.events;
      if (dc && dc.readyState === 'open') {
        dc.send(JSON.stringify(msg));
      }
    }

    async sendBulk(msg) {
      if (this.nativeSession && this.sessionId) {
        this.sendSignal({ type: 'native-bulk', sessionId: this.sessionId, payload: msg });
        return;
      }
      const dc = this.channels.bulk;
      if (!dc || dc.readyState !== 'open') return;
      if (dc.bufferedAmount > 512 * 1024) {
        await new Promise((resolve) => {
          const onLow = () => {
            dc.removeEventListener('bufferedamountlow', onLow);
            resolve();
          };
          dc.addEventListener('bufferedamountlow', onLow);
          setTimeout(() => {
            dc.removeEventListener('bufferedamountlow', onLow);
            resolve();
          }, 500);
        });
      }
      dc.send(JSON.stringify(msg));
    }

    async _handleDataMessage(kind, msg) {
      if (this.role === 'host') {
        if (kind === 'mouseFast' || (kind === 'events' && ['move', 'mouse', 'wheel', 'key', 'combo', 'releaseAll', 'privacy', 'mute', 'annotate'].includes(msg.type))) {
          if (msg.type === 'privacy' && this.isLoopbackSession && msg.enable && !msg.forceLoopback) {
            this.sendEvent({ type: 'host-notice', text: '本机回环演练模式下已保护防遮挡：跳过物理全屏黑屏，跨机远控时将正常生效' });
            return;
          }
          if (this.cb.onHostInputCommand) this.cb.onHostInputCommand(msg);
          return;
        }
        if (kind === 'events' && msg.type === 'stream-config') {
          this._quality = msg.quality || this._quality;
          this._fps = msg.fps || this._fps;
          this._bitrateKbps = msg.bitrateKbps || this._bitrateKbps;
          await this.applyStreamParameters();
          return;
        }
        if (kind === 'events' && msg.type === 'clipboard-push') {
          try { await navigator.clipboard.writeText(msg.text || ''); } catch {}
          return;
        }
        if (kind === 'events' && msg.type === 'clipboard-pull') {
          try {
            const text = await navigator.clipboard.readText();
            this.sendEvent({ type: 'clipboard-data', text });
          } catch {}
          return;
        }
        if (kind === 'bulk') {
          if (this.cb.onHostBulkMessage) this.cb.onHostBulkMessage(msg);
          return;
        }
      } else if (this.role === 'controller') {
        if (kind === 'events') {
          if (msg.type === 'host-notice' && this.cb.onToast) this.cb.onToast(msg.text);
          if (msg.type === 'clipboard-data' && this.cb.onClipboardData) this.cb.onClipboardData(msg.text);
        } else if (kind === 'bulk') {
          if (this.cb.onControllerBulkMessage) this.cb.onControllerBulkMessage(msg);
        }
      }
    }

    async applyStreamParameters() {
      if (!this.pc || this.role !== 'host') return;
      const preset = QUALITY_PRESETS[this._quality] || QUALITY_PRESETS.native;
      const isUnlimited = this._quality === 'unlimited';

      for (const sender of this.pc.getSenders()) {
        if (!sender.track || sender.track.kind !== 'video') continue;
        try {
          if (isUnlimited) {
            await sender.track.applyConstraints({});
            sender.track.contentHint = 'detail';
          } else {
            const cons = {};
            if (preset.width && preset.height) {
              cons.width = { ideal: preset.width, max: preset.width };
              cons.height = { ideal: preset.height, max: preset.height };
            }
            if (this._fps) {
              cons.frameRate = { ideal: Number(this._fps), max: Number(this._fps) };
            }
            await sender.track.applyConstraints(cons);
          }
        } catch {}

        try {
          const params = sender.getParameters();
          if (!params.encodings || params.encodings.length === 0) {
            params.encodings = [{}];
          }
          const enc = params.encodings[0];
          if (isUnlimited) {
            delete enc.maxBitrate;
            delete enc.maxFramerate;
            enc.scaleResolutionDownBy = 1.0;
            params.degradationPreference = 'maintain-resolution';
          } else {
            if (this._bitrateKbps && this._bitrateKbps !== 'auto') {
              enc.maxBitrate = Number(this._bitrateKbps) * 1000;
            } else {
              delete enc.maxBitrate;
            }
            if (this._fps) {
              enc.maxFramerate = Number(this._fps);
            }
            params.degradationPreference = 'balanced';
          }
          await sender.setParameters(params);
        } catch {}
      }
    }

    _startStatsLoop() {
      if (this.statsTimer) clearInterval(this.statsTimer);
      this._lastStats = { bytes: 0, ts: performance.now() };
      this.statsTimer = setInterval(async () => {
        if (!this.pc || !this.cb.onStats) return;
        try {
          const report = await this.pc.getStats();
          let rttMs = null;
          let fps = null;
          let bytesNow = 0;
          let connMode = 'P2P';

          let activePairId = null;
          report.forEach((stat) => {
            if (stat.type === 'transport' && stat.selectedCandidatePairId) {
              activePairId = stat.selectedCandidatePairId;
            }
          });
          report.forEach((stat) => {
            if (stat.type === 'candidate-pair' && (stat.id === activePairId || stat.nominated)) {
              if (typeof stat.currentRoundTripTime === 'number') {
                rttMs = Math.round(stat.currentRoundTripTime * 1000);
              }
              const local = report.get(stat.localCandidateId);
              const remote = report.get(stat.remoteCandidateId);
              if ((local && local.candidateType === 'relay') || (remote && remote.candidateType === 'relay')) {
                connMode = 'TURN 中继';
              } else {
                connMode = 'P2P 直连';
              }
            }
            if (stat.type === 'inbound-rtp' && stat.kind === 'video') {
              if (typeof stat.framesPerSecond === 'number') fps = Math.round(stat.framesPerSecond);
              bytesNow += stat.bytesReceived || 0;
            } else if (stat.type === 'outbound-rtp' && stat.kind === 'video') {
              if (typeof stat.framesPerSecond === 'number' && fps === null) fps = Math.round(stat.framesPerSecond);
              bytesNow += stat.bytesSent || 0;
            }
          });

          const now = performance.now();
          const dt = Math.max(0.2, (now - this._lastStats.ts) / 1000);
          const mbps = (((bytesNow - this._lastStats.bytes) * 8) / (dt * 1000000)).toFixed(1);
          this._lastStats = { bytes: bytesNow, ts: now };

          this.cb.onStats({
            connMode,
            rttMs: rttMs !== null ? rttMs : '--',
            fps: fps !== null ? fps : '--',
            mbps: Number(mbps) >= 0 ? mbps : '0.0'
          });
        } catch {}
      }, 1000);
    }

    endSession(notifyPeer = true, opts = {}) {
      if (notifyPeer && this.sessionId) {
        this.sendSignal({ type: 'end-session', sessionId: this.sessionId });
      }
      if (this.statsTimer) {
        clearInterval(this.statsTimer);
        this.statsTimer = null;
      }
      if (this._nativeStatsTimer) {
        clearInterval(this._nativeStatsTimer);
        this._nativeStatsTimer = null;
      }
      this.nativeSession = false;
      for (const key of Object.keys(this.channels)) {
        try { if (this.channels[key]) this.channels[key].close(); } catch {}
        this.channels[key] = null;
      }
      if (this.pc) {
        try { this.pc.close(); } catch {}
        this.pc = null;
      }
      this.remoteStream = null;
      const prevRole = this.role;
      this.sessionId = null;
      this.role = null;
      this.relayChain = [];
      if (prevRole === 'host' && !opts.skipHostRestore && this.cb.onHostSessionEnded) {
        this.cb.onHostSessionEnded();
      }
      if (this.cb.onSessionEnded) {
        this.cb.onSessionEnded(prevRole);
      }
    }

    static async testDiagnostics(wsUrl, token, iceServers) {
      const result = { wsRttMs: null, wsError: null, candidates: { host: 0, srflx: 0, relay: 0 } };
      // 1. Test WebSocket RTT
      await new Promise((resolve) => {
        const u = new URL(wsUrl);
        if (token) u.searchParams.set('token', token);
        const t0 = performance.now();
        const ws = new WebSocket(u.toString());
        const timer = setTimeout(() => {
          result.wsError = '连接超时';
          try { ws.close(); } catch {}
          resolve();
        }, 4000);
        ws.onopen = () => ws.send(JSON.stringify({ type: 'ping', ts: Date.now() }));
        ws.onmessage = (ev) => {
          try {
            const m = JSON.parse(ev.data);
            if (m.type === 'pong') {
              result.wsRttMs = Math.round(performance.now() - t0);
              clearTimeout(timer);
              ws.close();
              resolve();
            }
          } catch {}
        };
        ws.onerror = () => {
          result.wsError = '无法连接信令服务器';
          clearTimeout(timer);
          resolve();
        };
      });

      // 2. Gather ICE candidates
      await new Promise((resolve) => {
        const pc = new RTCPeerConnection({ iceServers: iceServers && iceServers.length ? iceServers : DEFAULT_ICE_SERVERS });
        pc.createDataChannel('diag');
        const timer = setTimeout(() => {
          try { pc.close(); } catch {}
          resolve();
        }, 3500);
        pc.onicecandidate = (ev) => {
          if (!ev.candidate) {
            clearTimeout(timer);
            try { pc.close(); } catch {}
            resolve();
            return;
          }
          const typ = ev.candidate.type;
          if (typ && result.candidates[typ] !== undefined) {
            result.candidates[typ]++;
          }
        };
        pc.createOffer().then((o) => pc.setLocalDescription(o)).catch(() => {
          clearTimeout(timer);
          resolve();
        });
      });

      return result;
    }
  }

  global.WaterTubeRTC = WaterTubeRTC;
  global.WATERTUBE_DEFAULT_ICE = DEFAULT_ICE_SERVERS;
})(window);
