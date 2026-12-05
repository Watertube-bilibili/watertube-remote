(function () {
  'use strict';

  const STORAGE_KEYS = {
    theme: 'wt_theme',
    deviceId: 'wt_device_id',
    unattended: 'wt_unattended_pass',
    serverMode: 'wt_server_mode',
    customWs: 'wt_custom_ws',
    customToken: 'wt_custom_token',
    iceServers: 'wt_ice_servers',
    wolDevices: 'wt_wol_devices'
  };

  function gen9Digits() {
    const num = Math.floor(100000000 + Math.random() * 900000000);
    return String(num);
  }
  function gen6Digits() {
    return String(Math.floor(100000 + Math.random() * 900000));
  }
  function formatDeviceId(id) {
    const clean = String(id || '').replace(/\D/g, '').slice(0, 9);
    return clean.replace(/(\d{3})(?=\d)/g, '$1 ');
  }

  // Toast helper (elastic pop-in)
  let toastTimer = null;
  function showToast(msg) {
    const el = document.getElementById('toast-pill');
    el.textContent = msg;
    el.classList.remove('is-hidden');
    if (window.WaterTubeLiquidGlass) window.WaterTubeLiquidGlass.springPop(el);
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add('is-hidden'), 2800);
  }

  // Theme switch (Pearl Light default vs Midnight Twilight)
  const themeBtn = document.getElementById('theme-toggle-btn');
  const themeLabel = document.getElementById('theme-label');
  function applyTheme(theme) {
    document.documentElement.setAttribute('data-theme', theme);
    localStorage.setItem(STORAGE_KEYS.theme, theme);
    themeLabel.textContent = theme === 'twilight' ? '暗夜' : '明亮';
  }
  applyTheme(localStorage.getItem(STORAGE_KEYS.theme) || 'pearl');
  themeBtn.addEventListener('click', () => {
    const cur = document.documentElement.getAttribute('data-theme');
    applyTheme(cur === 'twilight' ? 'pearl' : 'twilight');
  });

  // Navigation Tabs with Elastic Liquid Droplet Lens ("duang duang" spring physics)
  const navSlider = document.getElementById('nav-slider');
  function updateNavSlider(immediate) {
    const activeTab = document.querySelector('.nav-tab.is-active');
    if (!navSlider || !activeTab) return;
    if (window.WaterTubeLiquidGlass) {
      window.WaterTubeLiquidGlass.dropletSlider(navSlider, activeTab, Boolean(immediate));
    } else {
      navSlider.style.width = `${activeTab.offsetWidth}px`;
      navSlider.style.transform = `translateX(${activeTab.offsetLeft}px)`;
    }
  }
  requestAnimationFrame(() => updateNavSlider(true));
  window.addEventListener('resize', () => updateNavSlider(true));

  document.querySelectorAll('.nav-tab').forEach((tab) => {
    tab.addEventListener('click', () => {
      document.querySelectorAll('.nav-tab').forEach((t) => t.classList.remove('is-active'));
      document.querySelectorAll('.tab-panel').forEach((p) => p.classList.remove('is-active'));
      tab.classList.add('is-active');
      document.getElementById(`panel-${tab.dataset.tab}`)?.classList.add('is-active');
      updateNavSlider(false);
    });
  });

  // Local Host Identity
  let myDeviceId = localStorage.getItem(STORAGE_KEYS.deviceId) || gen9Digits();
  localStorage.setItem(STORAGE_KEYS.deviceId, myDeviceId);
  let myPasscode = gen6Digits();
  let myUnattended = localStorage.getItem(STORAGE_KEYS.unattended) || '';
  let localInfo = { hostname: 'Windows PC', monitors: [{ index: 0, width: 1920, height: 1080 }], isLoopbackCaller: false, lanUrls: [] };
  let connMode = 'desktop';

  document.getElementById('my-device-id').textContent = formatDeviceId(myDeviceId);
  document.getElementById('my-passcode').textContent = myPasscode;
  document.getElementById('unattended-pass-input').value = myUnattended;

  // Determine default local WebSocket URL (safe under Android APK file:// and GitHub Pages)
  const isFileOrigin = location.protocol === 'file:';
  const isStaticWebHost = isFileOrigin || location.hostname.endsWith('.github.io');
  function getLocalWsUrl() {
    if (isStaticWebHost) return 'ws://183.66.27.19:40767/ws';
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    return `${proto}//${location.host}/ws`;
  }

  function getActiveServerConfig() {
    const mode = localStorage.getItem(STORAGE_KEYS.serverMode) || (isStaticWebHost ? 'custom' : 'local');
    const customWs = localStorage.getItem(STORAGE_KEYS.customWs) || '';
    const customToken = localStorage.getItem(STORAGE_KEYS.customToken) || '';
    return {
      mode,
      wsUrl: mode === 'custom' && customWs ? customWs : getLocalWsUrl(),
      token: mode === 'custom' ? customToken : ''
    };
  }

  function loadIceServers() {
    try {
      const saved = localStorage.getItem(STORAGE_KEYS.iceServers);
      if (saved) return JSON.parse(saved);
    } catch {}
    return window.WATERTUBE_DEFAULT_ICE;
  }

  // Host API helper (only works when served from loopback desktop client)
  async function hostApi(endpoint, payload) {
    const opts = payload !== undefined
      ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(payload) }
      : { method: 'GET' };
    const res = await fetch(endpoint, opts);
    if (!res.ok) throw new Error('Host API unavailable');
    return res.json();
  }

  // RTC & HUD initialization
  const rtc = new window.WaterTubeRTC({
    onSignalState(st) {
      const dot = document.getElementById('signal-dot');
      const txt = document.getElementById('signal-status-text');
      dot.classList.remove('is-online', 'is-error');
      const cfg = getActiveServerConfig();
      if (st === 'connected') {
        dot.classList.add('is-online');
        txt.textContent = cfg.mode === 'custom' ? '自建信令已连接' : '本机信令在线';
      } else if (st === 'error') {
        dot.classList.add('is-error');
        txt.textContent = '信令连接异常';
      } else {
        txt.textContent = '信令未连接';
      }
    },
    onWelcome(msg) {
      if (msg.authenticated) {
        rtc.sendSignal({
          type: 'register-host',
          deviceId: myDeviceId,
          passcode: myPasscode,
          unattended: myUnattended,
          hostname: localInfo.hostname,
          monitors: localInfo.monitors,
          mac: localInfo.mac || ''
        });
        rtc.sendSignal({ type: 'list-peers' });
      }
    },
    onPeersList(peers) {
      renderOnlinePeers(peers);
    },
    onConnectRejected(reason) {
      showToast(reason);
    },
    onCaptureState(active) {
      const badge = document.getElementById('host-ready-badge');
      const btnText = document.getElementById('start-host-share-text');
      badge.textContent = active ? '共享源就绪' : '未开启共享源';
      badge.classList.toggle('is-live', active);
      btnText.textContent = active ? '切换桌面共享源' : '开启桌面共享源（准备被控）';
    },
    onSessionStarted(info) {
      document.getElementById('remote-stage').classList.remove('is-hidden');
      hud.setMonitors(info.monitors || []);
      if (info.mode === 'terminal') {
        openDrawer('terminal');
      }
    },
    onRemoteStream(stream) {
      const vid = document.getElementById('remote-video');
      vid.srcObject = stream;
      vid.play().catch(() => {});
    },
    onSessionEnded(prevRole) {
      if (prevRole === 'controller' || isDemoSession) {
        isDemoSession = false;
        document.getElementById('remote-stage').classList.add('is-hidden');
        document.getElementById('remote-video').srcObject = null;
        document.getElementById('remote-video').classList.remove('is-hidden');
        document.getElementById('demo-desktop-canvas').classList.add('is-hidden');
        document.getElementById('side-drawer').classList.add('is-hidden');
        document.getElementById('virtual-pad').classList.add('is-hidden');
      }
    },
    onHostSessionEnded() {
      if (localInfo.isLoopbackCaller) {
        hostApi('/api/host/command', { type: 'restore' }).catch(() => {});
      }
    },
    onStats(stats) {
      hud.updateStats(stats);
    },
    onToast: showToast,
    onClipboardData(text) {
      navigator.clipboard?.writeText(text || '').then(() => showToast('已同步远端剪贴板到本地')).catch(() => {});
    },
    onHostInputCommand(cmd) {
      if (localInfo.isLoopbackCaller) {
        hostApi('/api/host/command', cmd).catch(() => {});
      }
    },
    async onHostBulkMessage(msg) {
      if (!localInfo.isLoopbackCaller) return;
      if (msg.type === 'file-chunk') {
        try {
          const r = await hostApi('/api/host/files/save', msg);
          if (msg.done) rtc.sendBulk({ type: 'file-saved', transferId: msg.transferId, name: r.name });
        } catch (err) {
          rtc.sendBulk({ type: 'file-error', transferId: msg.transferId, error: err.message });
        }
      } else if (msg.type === 'fs-list') {
        try {
          const r = await hostApi('/api/host/files/list', { dir: msg.dir || '' });
          rtc.sendBulk({ type: 'fs-list-res', ...r });
        } catch (err) {
          rtc.sendBulk({ type: 'fs-list-res', error: err.message, items: [] });
        }
      } else if (msg.type === 'fs-pull') {
        try {
          let offset = 0;
          while (true) {
            const chunk = await hostApi('/api/host/files/read', { path: msg.path, offset, length: 32768 });
            await rtc.sendBulk({
              type: 'fs-pull-chunk',
              transferId: msg.transferId,
              name: chunk.name,
              size: chunk.size,
              offset: chunk.offset,
              eof: chunk.eof,
              dataBase64: chunk.dataBase64
            });
            offset += 32768;
            if (chunk.eof) break;
          }
        } catch (err) {
          rtc.sendBulk({ type: 'file-error', transferId: msg.transferId, error: err.message });
        }
      } else if (msg.type === 'shell-open') {
        rtc.sendSignal({ type: 'host-shell-open', sessionId: msg.sessionId });
      } else if (msg.type === 'shell-write') {
        rtc.sendSignal({ type: 'host-shell-write', sessionId: msg.sessionId, data: msg.data });
      } else if (msg.type === 'shell-close') {
        rtc.sendSignal({ type: 'host-shell-close', sessionId: msg.sessionId });
      } else if (msg.type === 'tunnel-open') {
        rtc.sendSignal({ type: 'host-tunnel-open', connId: msg.connId, host: msg.host, port: msg.port });
      } else if (msg.type === 'tunnel-data') {
        rtc.sendSignal({ type: 'host-tunnel-data', connId: msg.connId, dataBase64: msg.dataBase64 });
      } else if (msg.type === 'tunnel-close') {
        rtc.sendSignal({ type: 'host-tunnel-close', connId: msg.connId });
      }
    },
    onControllerBulkMessage(msg) {
      handleControllerBulk(msg);
    },
    onTunnelStatus(msg) {
      if (msg.type === 'ctrl-tunnel-started') {
        activeTunnels.push(msg);
        renderTunnels();
        showToast(`端口映射已开启：127.0.0.1:${msg.listenPort}`);
      } else if (msg.type === 'ctrl-tunnel-error') {
        showToast(`端口映射失败：${msg.error}`);
      }
    }
  });

  const hud = window.initWaterTubeHud(rtc, { onToast: showToast });
  rtc.setIceServers(loadIceServers());

  // Initialize server info + native monitors + optional server-provided TURN credentials
  async function fetchServerTurnCredentials(wsUrl) {
    try {
      const u = new URL(wsUrl);
      const httpProto = u.protocol === 'wss:' ? 'https:' : 'http:';
      const apiBase = `${httpProto}//${u.host}`;
      if (location.protocol === 'https:' && httpProto === 'http:') return;
      const res = await fetch(`${apiBase}/api/turn-credentials`);
      if (!res.ok) return;
      const json = await res.json();
      if (json.ok && Array.isArray(json.iceServers) && json.iceServers.length > 0 && !localStorage.getItem(STORAGE_KEYS.iceServers)) {
        const merged = [...window.WATERTUBE_DEFAULT_ICE, ...json.iceServers];
        rtc.setIceServers(merged);
      }
    } catch {}
  }

  async function bootstrap() {
    if (!isStaticWebHost) {
      try {
        const infoRes = await fetch('./api/info');
        localInfo = await infoRes.json();
        const lanUrl = localInfo.lanUrls && localInfo.lanUrls[0] ? localInfo.lanUrls[0] : location.origin;
        document.getElementById('lan-web-url').textContent = lanUrl;
        document.getElementById('runtime-mode-label').textContent = localInfo.isLoopbackCaller ? '桌面端 · 主控/被控一体' : '网页远控端';
      } catch {}
    } else if (isFileOrigin) {
      document.getElementById('lan-web-url').textContent = 'Android 客户端（请在自建服务器填入信令）';
      document.getElementById('runtime-mode-label').textContent = 'Android 客户端 · 移动远控';
    } else {
      document.getElementById('lan-web-url').textContent = 'http://183.66.27.19:40767';
      document.getElementById('runtime-mode-label').textContent = '网页远控端 (GitHub Pages)';
    }

    if (localInfo.isLoopbackCaller) {
      try {
        const st = await hostApi('/api/host/state');
        localInfo.monitors = st.monitors || localInfo.monitors;
        document.getElementById('host-bridge-status').textContent =
          `本地 Win32 输入桥接就绪 · 检测到 ${localInfo.monitors.length} 块屏幕 · 下载目录 ${st.downloadDir}`;
        syncPermissionCheckboxes(st.permissions);
        renderLanPeers(st.lanPeers || []);
      } catch {
        document.getElementById('host-bridge-status').textContent = '原生 Win32 助手未启动，仅网页信号与媒体模式可用';
      }
    } else {
      document.getElementById('host-bridge-status').textContent = '当前为浏览器控制端视图，可直接连接桌面端设备码。';
    }

    const srvCfg = getActiveServerConfig();
    initServerTab(srvCfg);
    await fetchServerTurnCredentials(srvCfg.wsUrl);
    rtc.connectSignaling(srvCfg.wsUrl, srvCfg.token);
  }

  // Host Credential UI Actions
  document.getElementById('copy-id-btn').addEventListener('click', () => {
    navigator.clipboard?.writeText(myDeviceId).then(() => showToast('已复制设备码'));
  });
  document.getElementById('refresh-pass-btn').addEventListener('click', () => {
    myPasscode = gen6Digits();
    document.getElementById('my-passcode').textContent = myPasscode;
    rtc.sendSignal({ type: 'update-host', passcode: myPasscode });
    showToast('动态密码已刷新');
  });
  document.getElementById('save-unattended-btn').addEventListener('click', () => {
    myUnattended = document.getElementById('unattended-pass-input').value.trim();
    localStorage.setItem(STORAGE_KEYS.unattended, myUnattended);
    rtc.sendSignal({ type: 'update-host', unattended: myUnattended });
    showToast(myUnattended ? '固定无人值守密码已保存' : '已清除固定密码');
  });
  document.getElementById('copy-lan-url-btn').addEventListener('click', () => {
    const url = document.getElementById('lan-web-url').textContent;
    navigator.clipboard?.writeText(url).then(() => showToast('已复制网页端直连地址'));
  });
  document.getElementById('start-host-share-btn').addEventListener('click', async () => {
    try {
      await rtc.startLocalCapture();
      showToast('桌面共享源已就绪，等待远端连接');
    } catch (err) {
      showToast('无法开启共享源：' + err.message);
    }
  });

  // Connect Dialer
  document.querySelectorAll('[data-conn-mode]').forEach((btn) => {
    btn.addEventListener('click', () => {
      connMode = btn.dataset.connMode;
      document.querySelectorAll('[data-conn-mode]').forEach((b) => b.classList.toggle('is-selected', b === btn));
    });
  });

  document.getElementById('connect-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const targetId = document.getElementById('target-id-input').value.replace(/\s+/g, '');
    const passcode = document.getElementById('target-pass-input').value.trim();
    if (!targetId || !passcode) return;
    rtc.sendSignal({ type: 'connect-request', targetId, passcode, mode: connMode });
  });

  let isDemoSession = false;
  function renderDemoDesktopCanvas() {
    const c = document.getElementById('demo-desktop-canvas');
    const ctx = c.getContext('2d');
    const w = c.width;
    const h = c.height;

    // Rich macOS/Apple spatial mesh desktop wallpaper behind the floating Liquid Glass HUD
    const bg = ctx.createLinearGradient(0, 0, w, h);
    bg.addColorStop(0, '#0c1b3a');
    bg.addColorStop(0.45, '#19458f');
    bg.addColorStop(1, '#0d2248');
    ctx.fillStyle = bg;
    ctx.fillRect(0, 0, w, h);

    const orb1 = ctx.createRadialGradient(w * 0.28, h * 0.22, 10, w * 0.28, h * 0.22, 340);
    orb1.addColorStop(0, 'rgba(56, 189, 248, 0.72)');
    orb1.addColorStop(1, 'rgba(56, 189, 248, 0)');
    ctx.fillStyle = orb1;
    ctx.fillRect(0, 0, w, h);

    const orb2 = ctx.createRadialGradient(w * 0.72, h * 0.35, 10, w * 0.72, h * 0.35, 360);
    orb2.addColorStop(0, 'rgba(129, 140, 248, 0.65)');
    orb2.addColorStop(1, 'rgba(129, 140, 248, 0)');
    ctx.fillStyle = orb2;
    ctx.fillRect(0, 0, w, h);

    // Subtle geometric grid lines passing behind the HUD rim to showcase optical lensing
    ctx.strokeStyle = 'rgba(255, 255, 255, 0.10)';
    ctx.lineWidth = 1;
    for (let x = 80; x < w; x += 80) {
      ctx.beginPath();
      ctx.moveTo(x, 0);
      ctx.lineTo(x, h);
      ctx.stroke();
    }
    for (let y = 72; y < h; y += 72) {
      ctx.beginPath();
      ctx.moveTo(0, y);
      ctx.lineTo(w, y);
      ctx.stroke();
    }

    // Crisp simulated remote IDE / terminal window positioned behind HUD area
    ctx.fillStyle = 'rgba(12, 18, 34, 0.90)';
    ctx.strokeStyle = 'rgba(255, 255, 255, 0.20)';
    ctx.lineWidth = 1.5;
    ctx.fillRect(160, 72, 960, 520);
    ctx.strokeRect(160, 72, 960, 520);

    ctx.fillStyle = 'rgba(255, 255, 255, 0.08)';
    ctx.fillRect(160, 72, 960, 42);
    ctx.fillStyle = '#f8fafc';
    ctx.font = '600 15px sans-serif';
    ctx.fillText('DESKTOP-MAIN — 远程桌面实时画面 (2560 × 1440 · 硬件零拷贝)', 190, 99);

    ctx.font = '15px monospace';
    ctx.fillStyle = '#60a5fa';
    ctx.fillText('PS C:\\Users\\WaterTube> watertube-remote --status', 196, 160);
    ctx.fillStyle = '#e2e8f0';
    ctx.fillText('Route: P2P Direct (srflx <-> srflx) · RTT 4 ms · 144 FPS · 28.4 Mbps', 196, 194);
    ctx.fillText('Optical HUD: Selective Liquid Glass + Hooke Spring Physics Active', 196, 226);
    ctx.fillStyle = '#93c5fd';
    ctx.fillText('Quality Tier: [Unlimited / 原画] — Hardware Zero-Copy Pipeline Ready', 196, 258);

    // Colorful dock cards along bottom
    ctx.fillStyle = 'rgba(255, 255, 255, 0.14)';
    ctx.fillRect(320, 646, 640, 50);
    ctx.strokeRect(320, 646, 640, 50);
  }

  document.getElementById('demo-hud-btn')?.addEventListener('click', () => {
    isDemoSession = true;
    renderDemoDesktopCanvas();
    document.getElementById('remote-video').classList.add('is-hidden');
    document.getElementById('demo-desktop-canvas').classList.remove('is-hidden');
    document.getElementById('remote-stage').classList.remove('is-hidden');
    const pop = document.getElementById('hud-popover');
    pop.classList.remove('is-hidden');
    if (window.WaterTubeLiquidGlass) window.WaterTubeLiquidGlass.springPop(pop);
    hud.setMonitors([
      { index: 0, width: 2560, height: 1440 },
      { index: 1, width: 1920, height: 1080 }
    ]);
    hud.updateStats({ connMode: 'P2P 直连', rttMs: 4, fps: 144, mbps: '28.4' });
    showToast('已进入悬浮球效果预览（点击“断开”返回主界面）');
  });

  document.getElementById('hud-disconnect-btn').addEventListener('click', () => {
    if (isDemoSession) {
      isDemoSession = false;
      document.getElementById('remote-stage').classList.add('is-hidden');
      document.getElementById('remote-video').classList.remove('is-hidden');
      document.getElementById('demo-desktop-canvas').classList.add('is-hidden');
      document.getElementById('hud-popover').classList.add('is-hidden');
    }
  });

  document.getElementById('loopback-test-btn').addEventListener('click', async () => {
    document.getElementById('target-id-input').value = formatDeviceId(myDeviceId);
    document.getElementById('target-pass-input').value = myPasscode;
    if (!rtc.localStream && connMode === 'desktop') {
      try { await rtc.startLocalCapture(); } catch {}
    }
    rtc.sendSignal({ type: 'connect-request', targetId: myDeviceId, passcode: myPasscode, mode: connMode });
  });

  document.getElementById('refresh-peers-btn').addEventListener('click', () => {
    rtc.sendSignal({ type: 'list-peers' });
  });

  function renderOnlinePeers(peers) {
    const box = document.getElementById('online-peers-list');
    const others = peers.filter((p) => p.deviceId !== myDeviceId);
    if (others.length === 0) {
      box.innerHTML = '<div class="empty-state">暂无其他在线设备，可点击右上角“本机回环演练”立即体验完整 HUD 与控制流。</div>';
      return;
    }
    box.innerHTML = '';
    others.forEach((p) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${escapeHtml(p.hostname || 'Windows PC')}</span>
          <span class="peer-sub mono-num">${formatDeviceId(p.deviceId)} · ${(p.monitors || []).length || 1} 屏在线</span>
        </div>
        <button type="button" class="glass-mini-btn">填入连接</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        document.getElementById('target-id-input').value = formatDeviceId(p.deviceId);
        document.getElementById('target-pass-input').focus();
      });
      box.appendChild(row);
    });
  }

  // LAN & WOL
  function renderLanPeers(peers) {
    const box = document.getElementById('lan-peers-list');
    if (!peers || peers.length === 0) {
      box.innerHTML = '<div class="empty-state">暂未发现同网段其他 WaterTube 设备（本机将持续监听 UDP 8788）。</div>';
      return;
    }
    box.innerHTML = '';
    peers.forEach((p) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${escapeHtml(p.hostname)}${p.self ? ' (本机)' : ''}</span>
          <span class="peer-sub mono-num">${formatDeviceId(p.deviceId)} · ${escapeHtml(p.ip)}:${p.port}</span>
        </div>
        <button type="button" class="glass-mini-btn">连接</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        document.getElementById('target-id-input').value = formatDeviceId(p.deviceId);
        document.querySelector('[data-tab="connect"]').click();
        document.getElementById('target-pass-input').focus();
      });
      box.appendChild(row);
    });
  }

  document.getElementById('refresh-lan-btn').addEventListener('click', async () => {
    if (!localInfo.isLoopbackCaller) return showToast('局域网 UDP 扫描仅在本地桌面端运行');
    try {
      const r = await hostApi('/api/host/lan-peers');
      renderLanPeers(r.peers || []);
    } catch {}
  });

  function loadWolDevices() {
    try { return JSON.parse(localStorage.getItem(STORAGE_KEYS.wolDevices) || '[]'); } catch { return []; }
  }
  function renderWolDevices() {
    const list = loadWolDevices();
    const box = document.getElementById('wol-saved-list');
    if (list.length === 0) {
      box.innerHTML = '<div class="empty-state">尚无保存的唤醒目标。</div>';
      return;
    }
    box.innerHTML = '';
    list.forEach((d, idx) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${escapeHtml(d.name)}</span>
          <span class="peer-sub mono-num">${escapeHtml(d.mac)} · ${escapeHtml(d.broadcastIp)}</span>
        </div>
        <div class="cred-value-wrap">
          <button type="button" class="glass-mini-btn wake-btn">唤醒</button>
          <button type="button" class="glass-mini-btn del-btn">移除</button>
        </div>
      `;
      row.querySelector('.wake-btn').addEventListener('click', async () => {
        try {
          await hostApi('/api/host/wol', d);
          showToast(`已发送 WOL 幻数包至 ${d.mac}`);
        } catch (err) {
          showToast('发送失败：' + err.message);
        }
      });
      row.querySelector('.del-btn').addEventListener('click', () => {
        const next = loadWolDevices().filter((_, i) => i !== idx);
        localStorage.setItem(STORAGE_KEYS.wolDevices, JSON.stringify(next));
        renderWolDevices();
      });
      box.appendChild(row);
    });
  }
  renderWolDevices();

  document.getElementById('wol-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    const name = document.getElementById('wol-name-input').value.trim();
    const mac = document.getElementById('wol-mac-input').value.trim();
    const broadcastIp = document.getElementById('wol-bcast-input').value.trim() || '255.255.255.255';
    const list = loadWolDevices();
    list.unshift({ name, mac, broadcastIp });
    localStorage.setItem(STORAGE_KEYS.wolDevices, JSON.stringify(list.slice(0, 20)));
    renderWolDevices();
    try {
      await hostApi('/api/host/wol', { mac, broadcastIp });
      showToast(`已保存并向 ${mac} 发送唤醒包`);
    } catch {
      showToast('已保存目标 MAC（需桌面本地服务端在线发送 UDP 唤醒包）');
    }
  });

  // Custom Server & ICE Settings
  function initServerTab(cfg) {
    document.querySelectorAll('[data-srv-mode]').forEach((b) => {
      b.classList.toggle('is-selected', b.dataset.srvMode === cfg.mode);
    });
    document.getElementById('custom-ws-url').value = localStorage.getItem(STORAGE_KEYS.customWs) || '';
    document.getElementById('custom-ws-token').value = localStorage.getItem(STORAGE_KEYS.customToken) || '';
    document.getElementById('ice-servers-json').value = JSON.stringify(loadIceServers(), null, 2);
  }

  document.querySelectorAll('[data-srv-mode]').forEach((btn) => {
    btn.addEventListener('click', () => {
      localStorage.setItem(STORAGE_KEYS.serverMode, btn.dataset.srvMode);
      document.querySelectorAll('[data-srv-mode]').forEach((b) => b.classList.toggle('is-selected', b === btn));
    });
  });

  document.getElementById('apply-server-btn').addEventListener('click', async () => {
    const wsUrl = document.getElementById('custom-ws-url').value.trim();
    const token = document.getElementById('custom-ws-token').value.trim();
    localStorage.setItem(STORAGE_KEYS.customWs, wsUrl);
    localStorage.setItem(STORAGE_KEYS.customToken, token);
    const cfg = getActiveServerConfig();
    await fetchServerTurnCredentials(cfg.wsUrl);
    rtc.connectSignaling(cfg.wsUrl, cfg.token);
    showToast('已应用信令配置并重连');
  });

  document.getElementById('preset-rainyun-btn')?.addEventListener('click', async () => {
    const rainUrl = 'ws://183.66.27.19:40767/ws';
    localStorage.setItem(STORAGE_KEYS.serverMode, 'custom');
    localStorage.setItem(STORAGE_KEYS.customWs, rainUrl);
    localStorage.setItem(STORAGE_KEYS.customToken, '');
    document.getElementById('custom-ws-url').value = rainUrl;
    document.getElementById('custom-ws-token').value = '';
    document.querySelectorAll('[data-srv-mode]').forEach((b) => {
      b.classList.toggle('is-selected', b.dataset.srvMode === 'custom');
    });
    await fetchServerTurnCredentials(rainUrl);
    rtc.connectSignaling(rainUrl, '');
    showToast('已切换至雨云重庆节点：183.66.27.19:40767');
  });

  document.getElementById('save-ice-btn').addEventListener('click', () => {
    try {
      const parsed = JSON.parse(document.getElementById('ice-servers-json').value);
      if (!Array.isArray(parsed)) throw new Error('必须为 JSON 数组');
      localStorage.setItem(STORAGE_KEYS.iceServers, JSON.stringify(parsed));
      rtc.setIceServers(parsed);
      showToast('STUN / TURN 节点配置已保存');
    } catch (err) {
      showToast('ICE JSON 格式有误：' + err.message);
    }
  });

  document.getElementById('reset-ice-btn').addEventListener('click', () => {
    localStorage.removeItem(STORAGE_KEYS.iceServers);
    rtc.setIceServers(window.WATERTUBE_DEFAULT_ICE);
    document.getElementById('ice-servers-json').value = JSON.stringify(window.WATERTUBE_DEFAULT_ICE, null, 2);
    showToast('已恢复默认公共 STUN');
  });

  document.getElementById('copy-selfhost-btn').addEventListener('click', () => {
    navigator.clipboard?.writeText(document.getElementById('selfhost-cmd').textContent).then(() => showToast('已复制自建启动命令'));
  });

  document.getElementById('test-ice-btn').addEventListener('click', async () => {
    const cfg = getActiveServerConfig();
    document.getElementById('diag-ws-rtt').textContent = '检测中…';
    document.getElementById('diag-ice-summary').textContent = '正在探测 ICE 候选…';
    const res = await window.WaterTubeRTC.testDiagnostics(cfg.wsUrl, cfg.token, loadIceServers());
    document.getElementById('diag-ws-rtt').textContent = res.wsError ? res.wsError : `${res.wsRttMs} ms`;
    document.getElementById('diag-ice-summary').textContent =
      `host: ${res.candidates.host} · srflx(STUN): ${res.candidates.srflx} · relay(TURN): ${res.candidates.relay}`;
  });

  // Security Permissions
  const permIds = {
    allowControl: 'perm-control',
    allowFiles: 'perm-files',
    allowTerminal: 'perm-terminal',
    allowPortForward: 'perm-tunnel',
    autoRestoreOnDisconnect: 'perm-restore'
  };
  function syncPermissionCheckboxes(perms) {
    if (!perms) return;
    Object.keys(permIds).forEach((k) => {
      const el = document.getElementById(permIds[k]);
      if (el) el.checked = Boolean(perms[k]);
    });
  }
  Object.keys(permIds).forEach((k) => {
    document.getElementById(permIds[k]).addEventListener('change', async (e) => {
      if (!localInfo.isLoopbackCaller) return showToast('仅桌面端本机可更改被控端安全策略');
      try {
        await hostApi('/api/host/permissions', { [k]: e.target.checked });
        showToast('安全策略已更新');
      } catch {}
    });
  });

  // Slide-over Drawer (Files, Terminal, TCP Tunnels)
  const sideDrawer = document.getElementById('side-drawer');
  function openDrawer(tabName) {
    sideDrawer.classList.remove('is-hidden');
    document.querySelectorAll('[data-drawer-tab]').forEach((b) => b.classList.toggle('is-selected', b.dataset.drawerTab === tabName));
    ['files', 'terminal', 'tunnels'].forEach((n) => {
      document.getElementById(`drawer-${n}`).classList.toggle('is-hidden', n !== tabName);
    });
    if (tabName === 'files' && rtc.role === 'controller') {
      rtc.sendBulk({ type: 'fs-list', dir: currentRemoteDir });
    }
  }
  document.getElementById('hud-files-btn').addEventListener('click', () => openDrawer('files'));
  document.getElementById('hud-devtools-btn').addEventListener('click', () => openDrawer('terminal'));
  document.getElementById('close-drawer-btn').addEventListener('click', () => sideDrawer.classList.add('is-hidden'));
  document.querySelectorAll('[data-drawer-tab]').forEach((b) => {
    b.addEventListener('click', () => openDrawer(b.dataset.drawerTab));
  });

  // File Transfer (Drag-drop & Picker + Remote Browse)
  let currentRemoteDir = '';
  let currentParentDir = '';
  const pullBuffers = new Map();

  async function sendFileOverP2P(file) {
    if (rtc.role !== 'controller') return;
    const transferId = Math.random().toString(36).slice(2, 10);
    const listEl = document.getElementById('transfer-progress-list');
    const row = document.createElement('div');
    row.className = 'peer-row';
    row.innerHTML = `<span class="peer-name">${escapeHtml(file.name)}</span><span class="peer-sub mono-num">0%</span>`;
    listEl.prepend(row);
    const pctEl = row.querySelector('.peer-sub');

    const chunkSize = 32768;
    let offset = 0;
    while (offset < file.size || file.size === 0) {
      const slice = file.slice(offset, offset + chunkSize);
      const buf = await slice.arrayBuffer();
      const b64 = arrayBufferToBase64(buf);
      const done = offset + chunkSize >= file.size;
      await rtc.sendBulk({
        type: 'file-chunk',
        transferId,
        fileName: file.name,
        offset,
        dataBase64: b64,
        done
      });
      offset += chunkSize;
      const pct = file.size ? Math.min(100, Math.round((offset / file.size) * 100)) : 100;
      pctEl.textContent = `${pct}%`;
      if (done) break;
    }
    pctEl.textContent = '已发送';
  }

  document.getElementById('file-upload-input').addEventListener('change', (e) => {
    for (const f of e.target.files) sendFileOverP2P(f);
    e.target.value = '';
  });

  const stageWrap = document.getElementById('stage-canvas-wrap');
  const dropOverlay = document.getElementById('drop-overlay');
  stageWrap.addEventListener('dragover', (e) => {
    if (rtc.role !== 'controller') return;
    e.preventDefault();
    dropOverlay.classList.remove('is-hidden');
  });
  stageWrap.addEventListener('dragleave', () => dropOverlay.classList.add('is-hidden'));
  stageWrap.addEventListener('drop', (e) => {
    e.preventDefault();
    dropOverlay.classList.add('is-hidden');
    if (e.dataTransfer?.files?.length) {
      openDrawer('files');
      for (const f of e.dataTransfer.files) sendFileOverP2P(f);
    }
  });

  document.getElementById('remote-ls-refresh').addEventListener('click', () => {
    rtc.sendBulk({ type: 'fs-list', dir: currentRemoteDir });
  });
  document.getElementById('remote-ls-up').addEventListener('click', () => {
    if (currentParentDir) rtc.sendBulk({ type: 'fs-list', dir: currentParentDir });
  });

  function renderRemoteFiles(res) {
    const box = document.getElementById('remote-files-list');
    if (res.error) {
      box.innerHTML = `<div class="empty-state">${escapeHtml(res.error)}</div>`;
      return;
    }
    currentRemoteDir = res.cwd || '';
    currentParentDir = res.parent || '';
    document.getElementById('remote-cwd').textContent = currentRemoteDir;
    box.innerHTML = '';
    (res.items || []).forEach((item) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${item.isDir ? '[文件夹] ' : ''}${escapeHtml(item.name)}</span>
          <span class="peer-sub mono-num">${item.isDir ? '目录' : formatBytes(item.size)}</span>
        </div>
        <button type="button" class="glass-mini-btn">${item.isDir ? '进入' : '下载'}</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        if (item.isDir) {
          rtc.sendBulk({ type: 'fs-list', dir: item.path });
        } else {
          const tid = Math.random().toString(36).slice(2, 10);
          pullBuffers.set(tid, { name: item.name, chunks: [] });
          rtc.sendBulk({ type: 'fs-pull', transferId: tid, path: item.path });
          showToast(`开始下载 ${item.name}`);
        }
      });
      box.appendChild(row);
    });
  }

  // Remote Terminal & Port Tunnels
  let shellId = 'ps-main';
  const termOut = document.getElementById('terminal-output');
  document.getElementById('open-shell-btn').addEventListener('click', () => {
    termOut.textContent = '[正在连接远端 PowerShell...]\n';
    rtc.sendBulk({ type: 'shell-open', sessionId: shellId });
  });
  document.getElementById('clear-shell-btn').addEventListener('click', () => {
    termOut.textContent = '';
  });
  document.getElementById('terminal-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const inp = document.getElementById('terminal-cmd-input');
    const cmd = inp.value;
    if (!cmd) return;
    inp.value = '';
    rtc.sendBulk({ type: 'shell-write', sessionId: shellId, data: cmd + '\r\n' });
  });

  const activeTunnels = [];
  function renderTunnels() {
    const box = document.getElementById('tunnels-list');
    box.innerHTML = '';
    activeTunnels.forEach((t, idx) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name mono-num">127.0.0.1:${t.listenPort} -> ${escapeHtml(t.targetHost)}:${t.targetPort}</span>
          <span class="peer-sub">P2P 隧道活跃</span>
        </div>
        <button type="button" class="glass-mini-btn">停止</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        rtc.sendSignal({ type: 'ctrl-tunnel-stop', ruleId: t.ruleId });
        activeTunnels.splice(idx, 1);
        renderTunnels();
      });
      box.appendChild(row);
    });
  }

  document.getElementById('tunnel-form').addEventListener('submit', (e) => {
    e.preventDefault();
    if (!localInfo.isLoopbackCaller) return showToast('本地 TCP 端口监听需在桌面端开启');
    const listenPort = Number(document.getElementById('tunnel-local-port').value);
    const targetHost = document.getElementById('tunnel-remote-host').value.trim() || '127.0.0.1';
    const targetPort = Number(document.getElementById('tunnel-remote-port').value);
    const ruleId = 'tun-' + Math.random().toString(36).slice(2, 8);
    rtc.sendSignal({ type: 'ctrl-tunnel-start', ruleId, listenPort, targetHost, targetPort });
  });

  function handleControllerBulk(msg) {
    if (msg.type === 'fs-list-res') return renderRemoteFiles(msg);
    if (msg.type === 'file-saved') return showToast(`远端已接收保存：${msg.name}`);
    if (msg.type === 'file-error') return showToast(`文件错误：${msg.error}`);
    if (msg.type === 'fs-pull-chunk') {
      const entry = pullBuffers.get(msg.transferId);
      if (!entry) return;
      if (msg.dataBase64) entry.chunks.push(base64ToUint8Array(msg.dataBase64));
      if (msg.eof) {
        const blob = new Blob(entry.chunks);
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = entry.name;
        a.click();
        URL.revokeObjectURL(url);
        pullBuffers.delete(msg.transferId);
        showToast(`下载完成：${entry.name}`);
      }
      return;
    }
    if (msg.type === 'shell-data') {
      termOut.textContent += msg.data;
      termOut.scrollTop = termOut.scrollHeight;
      return;
    }
    if (msg.type === 'shell-exit') {
      termOut.textContent += `\n[会话结束，退出码 ${msg.code}]\n`;
      return;
    }
    if (msg.type === 'tunnel-data') {
      rtc.sendSignal({ type: 'ctrl-tunnel-data', connId: msg.connId, dataBase64: msg.dataBase64 });
    } else if (msg.type === 'tunnel-close') {
      rtc.sendSignal({ type: 'ctrl-tunnel-close', connId: msg.connId });
    }
  }

  // Utils
  function escapeHtml(s) {
    return String(s || '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }
  function formatBytes(b) {
    if (b < 1024) return `${b} B`;
    if (b < 1048576) return `${(b / 1024).toFixed(1)} KB`;
    return `${(b / 1048576).toFixed(1)} MB`;
  }
  function arrayBufferToBase64(buf) {
    const bytes = new Uint8Array(buf);
    let bin = '';
    for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
  }
  function base64ToUint8Array(b64) {
    const bin = atob(b64);
    const out = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    return out;
  }

  bootstrap();
})();
