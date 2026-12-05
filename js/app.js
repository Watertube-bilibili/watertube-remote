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
    wolDevices: 'wt_wol_devices',
    recentPeers: 'wt_recent_peers'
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

  function activateTab(tabName) {
    const targetBtn = document.querySelector(`.nav-tab[data-tab="${tabName}"]`);
    if (!targetBtn) return;
    document.querySelectorAll('.nav-tab').forEach((t) => t.classList.remove('is-active'));
    document.querySelectorAll('.tab-panel').forEach((p) => p.classList.remove('is-active'));
    targetBtn.classList.add('is-active');
    document.getElementById(`panel-${tabName}`)?.classList.add('is-active');
    targetBtn.scrollIntoView?.({ behavior: 'smooth', inline: 'center', block: 'nearest' });
    updateNavSlider(false);
  }

  document.querySelectorAll('.nav-tab').forEach((tab) => {
    tab.addEventListener('click', () => activateTab(tab.dataset.tab));
  });

  document.getElementById('update-nav-pill')?.addEventListener('click', () => activateTab('security'));

  if (location.hash === '#update') {
    requestAnimationFrame(() => activateTab('security'));
  }

  // Recent Peers History (zero forced login, purely localStorage)
  function loadRecentPeers() {
    try { return JSON.parse(localStorage.getItem(STORAGE_KEYS.recentPeers) || '[]'); } catch { return []; }
  }
  function saveRecentPeer(deviceId, hostname) {
    const clean = String(deviceId || '').replace(/\s+/g, '');
    if (!clean) return;
    const next = [{ deviceId: clean, hostname: hostname || clean, ts: Date.now() }]
      .concat(loadRecentPeers().filter((p) => p.deviceId !== clean))
      .slice(0, 5);
    localStorage.setItem(STORAGE_KEYS.recentPeers, JSON.stringify(next));
    renderRecentPeers();
  }
  function renderRecentPeers() {
    const wrap = document.getElementById('recent-peers-wrap');
    const box = document.getElementById('recent-peers-list');
    if (!wrap || !box) return;
    const list = loadRecentPeers();
    wrap.classList.toggle('is-hidden', list.length === 0);
    box.innerHTML = '';
    list.forEach((p) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${escapeHtml(p.hostname || p.deviceId)}</span>
          <span class="peer-sub mono-num">${formatDeviceId(p.deviceId)}</span>
        </div>
        <button type="button" class="glass-mini-btn">填入</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        document.getElementById('target-id-input').value = formatDeviceId(p.deviceId);
        document.getElementById('target-pass-input').focus();
      });
      box.appendChild(row);
    });
  }
  document.getElementById('clear-recent-btn')?.addEventListener('click', () => {
    localStorage.removeItem(STORAGE_KEYS.recentPeers);
    renderRecentPeers();
  });
  renderRecentPeers();

  let onlinePeersCache = [];
  let demoRelayChain = [];
  let activeRelayChain = [];
  let pendingRelayOffer = null;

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
        const allowRelayEl = document.getElementById('perm-relay');
        rtc.sendSignal({
          type: 'register-host',
          deviceId: myDeviceId,
          passcode: myPasscode,
          unattended: myUnattended,
          hostname: localInfo.hostname,
          monitors: localInfo.monitors,
          mac: localInfo.mac || '',
          allowRelay: allowRelayEl ? allowRelayEl.checked : true
        });
        rtc.sendSignal({ type: 'list-peers' });
      }
    },
    onPeersList(peers) {
      onlinePeersCache = Array.isArray(peers) ? peers : [];
      renderOnlinePeers(onlinePeersCache);
      renderRelayPopoverPeers();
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
      const isNative = info.clientType === 'native-win32';
      document.getElementById('remote-video').classList.toggle('is-hidden', isNative);
      document.getElementById('remote-native-canvas')?.classList.toggle('is-hidden', !isNative);
      document.getElementById('demo-desktop-canvas').classList.add('is-hidden');
      document.getElementById('remote-stage').classList.remove('is-hidden');
      hud.setMonitors(info.monitors || []);
      activeRelayChain = Array.isArray(info.relayChain) ? info.relayChain : [];
      syncRelayBadgeAndChain(activeRelayChain);
      renderRelayPopoverPeers();
      if (info.targetId) {
        saveRecentPeer(info.targetId, info.hostname || info.targetId);
      }
      if (info.isRelayHandoff) {
        showToast(`已接住接力棒（第 ${activeRelayChain.length || 2} 棒）：${info.hostname || info.targetId}`);
      }
      if (info.mode === 'terminal') {
        openDrawer('terminal');
      }
    },
    onNativeFrame(payload) {
      const canvas = document.getElementById('remote-native-canvas');
      if (!canvas || !payload || !payload.jpegBase64) return;
      const ctx = canvas.getContext('2d');
      const img = new Image();
      img.onload = () => {
        if (canvas.width !== img.naturalWidth || canvas.height !== img.naturalHeight) {
          canvas.width = img.naturalWidth;
          canvas.height = img.naturalHeight;
        }
        ctx.drawImage(img, 0, 0);
      };
      img.src = 'data:image/jpeg;base64,' + payload.jpegBase64;
    },
    onNativeMonitors(monitors) {
      hud.setMonitors(monitors || []);
    },
    onRemoteStream(stream) {
      const vid = document.getElementById('remote-video');
      vid.srcObject = stream;
      vid.play().catch(() => {});
    },
    onSessionEnded(prevRole) {
      if (prevRole === 'controller' || isDemoSession) {
        isDemoSession = false;
        activeRelayChain = [];
        demoRelayChain = [];
        syncRelayBadgeAndChain([]);
        document.getElementById('remote-stage').classList.add('is-hidden');
        document.getElementById('remote-video').srcObject = null;
        document.getElementById('remote-video').classList.remove('is-hidden');
        document.getElementById('remote-native-canvas')?.classList.add('is-hidden');
        document.getElementById('demo-desktop-canvas').classList.add('is-hidden');
        document.getElementById('side-drawer').classList.add('is-hidden');
        document.getElementById('virtual-pad').classList.add('is-hidden');
        document.getElementById('hud-popover').classList.add('is-hidden');
        document.getElementById('hud-relay-popover')?.classList.add('is-hidden');
        document.getElementById('relay-baton-box')?.classList.add('is-hidden');
      }
    },
    onRelayOffer(offer) {
      pendingRelayOffer = offer;
      const banner = document.getElementById('relay-invite-banner');
      document.getElementById('relay-invite-title').textContent =
        `${offer.fromHostname || '伙伴电脑'} 正在把控制权接力给你（第 ${offer.nextHop || 2} 棒）`;
      document.getElementById('relay-invite-sub').textContent =
        `被控主机：${offer.hostHostname || offer.hostDeviceId} (${formatDeviceId(offer.hostDeviceId)})`;
      banner.classList.remove('is-hidden');
      if (window.WaterTubeLiquidGlass) window.WaterTubeLiquidGlass.springPop(banner);
    },
    onRelaySent(info) {
      showToast(`已向设备 ${formatDeviceId(info.targetDeviceId)} 递出接力棒，等待对方接住…`);
    },
    onRelayBatonCreated(info) {
      const box = document.getElementById('relay-baton-box');
      document.getElementById('baton-code-value').textContent = info.batonCode;
      box.classList.remove('is-hidden');
      showToast(`一次性接力棒码已生成：${info.batonCode}`);
    },
    onRelayHandedOff(info) {
      showToast(`控制权已成功接力给 ${info.nextHostname || formatDeviceId(info.nextDeviceId)}（共 ${(info.relayChain || []).length} 棒）`);
    },
    onRelayDeclined(info) {
      showToast(`${info.byHostname || '对方'} 暂未接住接力棒，你的远控会话保持不断开`);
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

  const hud = window.initWaterTubeHud(rtc, {
    onToast: showToast,
    onRelayPopoverOpen: () => {
      renderRelayPopoverPeers();
      syncRelayBadgeAndChain(isDemoSession ? demoRelayChain : activeRelayChain);
    }
  });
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
      await refreshUpdateStatus();
    } else {
      document.getElementById('host-bridge-status').textContent = '当前为浏览器控制端视图，可直接连接桌面端设备码。';
      setWebOnlyUpdaterState();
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
    rtc.sendSignal({
      type: 'connect-request',
      targetId,
      passcode,
      mode: connMode,
      ctrlDeviceId: myDeviceId,
      ctrlHostname: localInfo.hostname
    });
  });

  document.getElementById('relay-claim-form')?.addEventListener('submit', (e) => {
    e.preventDefault();
    const code = document.getElementById('relay-baton-input').value.trim().toUpperCase();
    if (!code) return;
    rtc.acceptRelayBaton(code, myDeviceId, localInfo.hostname);
    document.getElementById('relay-baton-input').value = '';
  });

  document.getElementById('accept-relay-invite-btn')?.addEventListener('click', () => {
    if (!pendingRelayOffer) return;
    const baton = pendingRelayOffer.batonCode;
    pendingRelayOffer = null;
    document.getElementById('relay-invite-banner')?.classList.add('is-hidden');
    rtc.acceptRelayBaton(baton, myDeviceId, localInfo.hostname);
  });

  document.getElementById('decline-relay-invite-btn')?.addEventListener('click', () => {
    if (!pendingRelayOffer) return;
    const baton = pendingRelayOffer.batonCode;
    pendingRelayOffer = null;
    document.getElementById('relay-invite-banner')?.classList.add('is-hidden');
    rtc.declineRelayBaton(baton);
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
    demoRelayChain = [{ deviceId: myDeviceId, hostname: localInfo.hostname || '本机电脑', hop: 1 }];
    activeRelayChain = demoRelayChain;
    renderDemoDesktopCanvas();
    document.getElementById('remote-video').classList.add('is-hidden');
    document.getElementById('demo-desktop-canvas').classList.remove('is-hidden');
    document.getElementById('remote-stage').classList.remove('is-hidden');
    const pop = document.getElementById('hud-popover');
    document.getElementById('hud-relay-popover')?.classList.add('is-hidden');
    pop.classList.remove('is-hidden');
    if (window.WaterTubeLiquidGlass) window.WaterTubeLiquidGlass.springPop(pop);
    hud.setMonitors([
      { index: 0, width: 2560, height: 1440 },
      { index: 1, width: 1920, height: 1080 }
    ]);
    syncRelayBadgeAndChain(demoRelayChain);
    renderRelayPopoverPeers();
    hud.updateStats({ connMode: 'P2P 直连', rttMs: 4, fps: 144, mbps: '28.4' });
    showToast('已进入悬浮球效果预览（点击“接力”或“断开”）');
  });

  document.getElementById('hud-disconnect-btn').addEventListener('click', () => {
    if (isDemoSession) {
      isDemoSession = false;
      demoRelayChain = [];
      activeRelayChain = [];
      syncRelayBadgeAndChain([]);
      document.getElementById('remote-stage').classList.add('is-hidden');
      document.getElementById('remote-video').classList.remove('is-hidden');
      document.getElementById('demo-desktop-canvas').classList.add('is-hidden');
      document.getElementById('hud-popover').classList.add('is-hidden');
      document.getElementById('hud-relay-popover')?.classList.add('is-hidden');
      document.getElementById('relay-baton-box')?.classList.add('is-hidden');
    }
  });

  document.getElementById('loopback-test-btn').addEventListener('click', async () => {
    document.getElementById('target-id-input').value = formatDeviceId(myDeviceId);
    document.getElementById('target-pass-input').value = myPasscode;
    if (!rtc.localStream && connMode === 'desktop') {
      try { await rtc.startLocalCapture(); } catch {}
    }
    rtc.sendSignal({
      type: 'connect-request',
      targetId: myDeviceId,
      passcode: myPasscode,
      mode: connMode,
      ctrlDeviceId: myDeviceId,
      ctrlHostname: localInfo.hostname
    });
  });

  function syncRelayBadgeAndChain(chain) {
    const badge = document.getElementById('hud-relay-badge');
    const chainBox = document.getElementById('relay-chain-view');
    const prevBtn = document.getElementById('relay-return-prev-btn');
    const list = Array.isArray(chain) ? chain : [];

    if (badge) {
      badge.classList.toggle('is-hidden', list.length === 0);
      if (list.length > 0) badge.textContent = `第 ${list.length} 棒`;
    }
    if (prevBtn) {
      prevBtn.classList.toggle('is-hidden', list.length < 2);
    }
    if (!chainBox) return;
    chainBox.innerHTML = '';
    if (list.length === 0) {
      chainBox.innerHTML = '<span class="relay-hop-pill is-current">第 1 棒 · 本机主控</span>';
      return;
    }
    list.forEach((entry, idx) => {
      if (idx > 0) {
        const arr = document.createElement('span');
        arr.className = 'relay-arrow';
        arr.textContent = '→';
        chainBox.appendChild(arr);
      }
      const pill = document.createElement('span');
      pill.className = 'relay-hop-pill' + (idx === list.length - 1 ? ' is-current' : '');
      pill.textContent = `第 ${entry.hop || idx + 1} 棒 · ${entry.hostname || formatDeviceId(entry.deviceId)}`;
      chainBox.appendChild(pill);
    });
  }

  function renderRelayPopoverPeers() {
    const box = document.getElementById('relay-peers-list');
    if (!box) return;
    const list = isDemoSession
      ? [
          { deviceId: '610293847', hostname: '伙伴电脑 B (演练)' },
          { deviceId: '904817263', hostname: '伙伴电脑 C (演练)' }
        ]
      : onlinePeersCache.filter((p) => p.deviceId !== myDeviceId);

    if (list.length === 0) {
      box.innerHTML = '<div class="empty-state">当前没有其他在线设备，可点击下方“生成接力棒码”把 6 位短码发给好友电脑接棒。</div>';
      return;
    }
    box.innerHTML = '';
    list.forEach((p) => {
      const row = document.createElement('div');
      row.className = 'peer-row';
      row.innerHTML = `
        <div class="peer-meta">
          <span class="peer-name">${escapeHtml(p.hostname || p.deviceId)}</span>
          <span class="peer-sub mono-num">${formatDeviceId(p.deviceId)}</span>
        </div>
        <button type="button" class="glass-mini-btn">传棒</button>
      `;
      row.querySelector('button').addEventListener('click', () => {
        if (isDemoSession) {
          demoRelayChain.push({ deviceId: p.deviceId, hostname: p.hostname, hop: demoRelayChain.length + 1 });
          syncRelayBadgeAndChain(demoRelayChain);
          showToast(`演练接力完成：当前第 ${demoRelayChain.length} 棒（${p.hostname}）`);
        } else {
          rtc.requestRelayHandoff(p.deviceId, '');
        }
      });
      box.appendChild(row);
    });
  }

  document.getElementById('relay-return-prev-btn')?.addEventListener('click', () => {
    const list = isDemoSession ? demoRelayChain : activeRelayChain;
    if (list.length < 2) return;
    const prevHop = list[list.length - 2];
    if (isDemoSession) {
      demoRelayChain.push({ deviceId: prevHop.deviceId, hostname: prevHop.hostname, hop: demoRelayChain.length + 1 });
      syncRelayBadgeAndChain(demoRelayChain);
      showToast(`已回传上一棒：${prevHop.hostname}（第 ${demoRelayChain.length} 棒）`);
    } else {
      rtc.requestRelayHandoff(prevHop.deviceId, '回传上一棒');
    }
  });

  document.getElementById('create-baton-btn')?.addEventListener('click', () => {
    if (isDemoSession) {
      const code = 'WT' + Math.random().toString(36).slice(2, 6).toUpperCase();
      document.getElementById('baton-code-value').textContent = code;
      document.getElementById('relay-baton-box')?.classList.remove('is-hidden');
      showToast(`演练接力棒码已生成：${code}`);
    } else {
      rtc.createRelayBaton('');
    }
  });

  document.getElementById('copy-baton-btn')?.addEventListener('click', () => {
    const code = document.getElementById('baton-code-value').textContent;
    if (code) navigator.clipboard?.writeText(code).then(() => showToast('已复制 6 位接力棒码'));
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
    allowRelay: 'perm-relay',
    autoRestoreOnDisconnect: 'perm-restore'
  };
  function syncPermissionCheckboxes(perms) {
    if (!perms) return;
    Object.keys(permIds).forEach((k) => {
      const el = document.getElementById(permIds[k]);
      if (el && perms[k] !== undefined) el.checked = Boolean(perms[k]);
    });
  }
  Object.keys(permIds).forEach((k) => {
    document.getElementById(permIds[k])?.addEventListener('change', async (e) => {
      if (!localInfo.isLoopbackCaller) return showToast('仅桌面端本机可更改被控端安全策略');
      try {
        await hostApi('/api/host/permissions', { [k]: e.target.checked });
        if (k === 'allowRelay') {
          rtc.sendSignal({ type: 'update-host', allowRelay: e.target.checked });
        }
        showToast('安全策略已更新');
      } catch {}
    });
  });

  // Non-Nagging Auto-Updater UI
  let updatePollTimer = null;
  function setWebOnlyUpdaterState() {
    const verEl = document.getElementById('update-version-badge');
    const latestEl = document.getElementById('update-latest-version');
    const badge = document.getElementById('update-status-badge');
    const notes = document.getElementById('update-notes-line');
    if (verEl) verEl.textContent = 'Web';
    if (latestEl) latestEl.textContent = '实时最新';
    if (badge) badge.textContent = '网页控制端';
    if (notes) notes.textContent = '当前在网页控制端运行，刷新页面即可保持最新；桌面客户端支持静默后台自动更新与本地覆盖安装。';
    const checkBtn = document.getElementById('check-update-btn');
    if (checkBtn) checkBtn.disabled = true;
  }

  function renderUpdateState(st) {
    if (!st) return;
    const verBadge = document.getElementById('update-version-badge');
    const statusBadge = document.getElementById('update-status-badge');
    const latestEl = document.getElementById('update-latest-version');
    const progRow = document.getElementById('update-progress-row');
    const progFill = document.getElementById('update-progress-fill');
    const progPct = document.getElementById('update-progress-pct');
    const notesLine = document.getElementById('update-notes-line');
    const dlBtn = document.getElementById('download-update-btn');
    const applyBtn = document.getElementById('apply-update-btn');
    const relLink = document.getElementById('release-page-link');
    const navPill = document.getElementById('update-nav-pill');
    const navText = document.getElementById('update-nav-text');

    if (verBadge) verBadge.textContent = `v${st.currentVersion}`;
    if (latestEl) latestEl.textContent = `v${st.latestVersion || st.currentVersion}`;
    if (relLink && st.releaseUrl) relLink.href = st.releaseUrl;
    if (st.prefs) {
      const ac = document.getElementById('pref-auto-check');
      const ad = document.getElementById('pref-auto-download');
      if (ac) ac.checked = Boolean(st.prefs.autoCheck);
      if (ad) ad.checked = Boolean(st.prefs.autoDownload);
    }

    const labelMap = {
      idle: '待检查',
      checking: '正在检查…',
      'up-to-date': '已是最新版',
      available: '发现新版本',
      downloading: '后台下载中',
      ready: '更新包就绪',
      error: '检查失败'
    };
    if (statusBadge) {
      statusBadge.textContent = labelMap[st.state] || st.state;
      statusBadge.classList.toggle('is-live', st.state === 'available' || st.state === 'ready');
    }

    const showProg = st.state === 'downloading' || st.state === 'ready';
    if (progRow) progRow.classList.toggle('is-hidden', !showProg);
    if (progFill) progFill.style.width = `${st.progressPct || 0}%`;
    if (progPct) progPct.textContent = `${st.progressPct || 0}%`;

    if (dlBtn) dlBtn.classList.toggle('is-hidden', st.state !== 'available');
    if (applyBtn) applyBtn.classList.toggle('is-hidden', st.state !== 'ready');

    if (notesLine) {
      if (st.error) {
        notesLine.textContent = st.error;
      } else if (st.state === 'ready') {
        notesLine.textContent = `已下载 ${st.assetName}（100%），点击“静默覆盖并重启”即可自动更新当前安装目录。`;
      } else if (st.state === 'available') {
        notesLine.textContent = st.releaseNotes || `新版本 v${st.latestVersion} 已发布，点击“下载更新包”后台下载。`;
      } else if (st.state === 'up-to-date') {
        notesLine.textContent = `当前 v${st.currentVersion} 已是最新版本，安静待命中。`;
      }
    }

    if (navPill && navText) {
      const hasNotice = st.state === 'available' || st.state === 'ready' || st.state === 'downloading';
      navPill.classList.toggle('is-hidden', !hasNotice);
      navText.textContent = st.state === 'ready' ? '新版本就绪' : st.state === 'downloading' ? `下载 ${st.progressPct || 0}%` : `v${st.latestVersion} 可用`;
    }

    if (st.state === 'downloading' && !updatePollTimer) {
      updatePollTimer = setInterval(refreshUpdateStatus, 700);
    } else if (st.state !== 'downloading' && updatePollTimer) {
      clearInterval(updatePollTimer);
      updatePollTimer = null;
    }
  }

  async function refreshUpdateStatus() {
    if (!localInfo.isLoopbackCaller) return;
    try {
      const st = await hostApi('/api/host/update/status');
      renderUpdateState(st);
    } catch {}
  }

  document.getElementById('check-update-btn')?.addEventListener('click', async () => {
    if (!localInfo.isLoopbackCaller) return;
    renderUpdateState({ ...(await hostApi('/api/host/update/status').catch(() => ({}))), state: 'checking' });
    try {
      const st = await hostApi('/api/host/update/check', {});
      renderUpdateState(st);
      if (st.state === 'up-to-date') showToast(`已是最新版本 v${st.currentVersion}`);
      else if (st.state === 'available') showToast(`发现新版本 v${st.latestVersion}`);
    } catch (err) {
      showToast('检查更新失败：' + err.message);
    }
  });

  document.getElementById('download-update-btn')?.addEventListener('click', async () => {
    if (!localInfo.isLoopbackCaller) return;
    try {
      const st = await hostApi('/api/host/update/download', {});
      renderUpdateState(st);
      if (st.state === 'ready') showToast('新版本下载完成，可随时静默更新');
    } catch (err) {
      showToast('下载失败：' + err.message);
    }
  });

  document.getElementById('apply-update-btn')?.addEventListener('click', async () => {
    if (!localInfo.isLoopbackCaller) return;
    try {
      const r = await hostApi('/api/host/update/apply', { activeSession: Boolean(rtc.sessionId) });
      showToast(r.message || '正在应用更新…');
    } catch (err) {
      showToast('无法立即应用更新，请先断开当前远控会话');
    }
  });

  ['pref-auto-check', 'pref-auto-download'].forEach((id) => {
    document.getElementById(id)?.addEventListener('change', async () => {
      if (!localInfo.isLoopbackCaller) return;
      try {
        const st = await hostApi('/api/host/update/prefs', {
          autoCheck: document.getElementById('pref-auto-check').checked,
          autoDownload: document.getElementById('pref-auto-download').checked
        });
        renderUpdateState(st);
        showToast('更新偏好已保存');
      } catch {}
    });
  });

  document.getElementById('drawer-ultrafile-btn')?.addEventListener('click', () => {
    window.open('https://watertube-bilibili.github.io/ultra-file/', '_blank', 'noopener,noreferrer');
  });

  // Ultra File (ultra-file-v1 12-char pairing code P2P transfer)
  let ufSession = null;
  let ufMode = 'receive';
  let ufSelectedFile = null;
  let ufShareUrl = '';
  let ufCodeRaw = '';

  function ufSetStatus(msg) {
    const el = document.getElementById('uf-status-line');
    if (el) el.textContent = msg;
  }

  function ufResetUi() {
    document.getElementById('uf-code-display').textContent = '— — —';
    document.getElementById('uf-copy-code-btn').classList.add('is-hidden');
    document.getElementById('uf-copy-link-btn').classList.add('is-hidden');
    document.getElementById('uf-incoming-row').classList.add('is-hidden');
    document.getElementById('uf-progress-row').classList.add('is-hidden');
    ufCodeRaw = '';
    ufShareUrl = '';
  }

  document.querySelectorAll('[data-uf-mode]').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (ufSession) {
        ufSession.close();
        ufSession = null;
      }
      ufMode = btn.dataset.ufMode;
      document.querySelectorAll('[data-uf-mode]').forEach((b) => b.classList.toggle('is-selected', b === btn));
      document.getElementById('uf-receive-pane').classList.toggle('is-hidden', ufMode !== 'receive');
      document.getElementById('uf-send-pane').classList.toggle('is-hidden', ufMode !== 'send');
      ufResetUi();
    });
  });

  function ufStartSession(file, peerCode) {
    if (!window.WaterTubeUltraFile) return showToast('Ultra File 模块未加载');
    if (ufSession) ufSession.close();
    ufResetUi();
    ufSession = new window.WaterTubeUltraFile.UltraFileSession({
      file,
      peerCode,
      iceServers: loadIceServers(),
      callbacks: {
        onStatus: ufSetStatus,
        onCodeReady(info) {
          ufCodeRaw = info.code;
          ufShareUrl = info.shareUrl;
          document.getElementById('uf-code-display').textContent = info.formatted;
          document.getElementById('uf-copy-code-btn').classList.remove('is-hidden');
          document.getElementById('uf-copy-link-btn').classList.remove('is-hidden');
        },
        onIncomingOffer(info) {
          document.getElementById('uf-incoming-name').textContent = info.name;
          document.getElementById('uf-incoming-size').textContent = info.sizeText;
          document.getElementById('uf-incoming-row').classList.remove('is-hidden');
        },
        onProgress(p) {
          document.getElementById('uf-progress-row').classList.remove('is-hidden');
          document.getElementById('uf-progress-fill').style.width = `${p.pct}%`;
          document.getElementById('uf-progress-pct').textContent = `${p.pct}%`;
          document.getElementById('uf-meter').textContent =
            `${window.WaterTubeUltraFile.sizeText(p.written)} / ${window.WaterTubeUltraFile.sizeText(p.total)}`;
        },
        onComplete(res) {
          showToast(res.direction === 'receive' ? `Ultra File 已接收：${res.name}` : `Ultra File 已安全送达：${res.name}`);
        },
        onClose() {
          ufSession = null;
        }
      }
    });
    try {
      ufSession.start();
    } catch (err) {
      ufSetStatus(err.message);
      showToast(err.message);
      ufSession = null;
    }
  }

  document.getElementById('uf-listen-btn')?.addEventListener('click', () => ufStartSession(null, ''));
  document.getElementById('uf-copy-code-btn')?.addEventListener('click', () => {
    if (ufCodeRaw) navigator.clipboard?.writeText(ufCodeRaw).then(() => showToast('已复制 12 位配对码'));
  });
  document.getElementById('uf-copy-link-btn')?.addEventListener('click', () => {
    if (ufShareUrl) navigator.clipboard?.writeText(ufShareUrl).then(() => showToast('已复制 Ultra File 直传链接'));
  });
  document.getElementById('uf-accept-btn')?.addEventListener('click', () => {
    document.getElementById('uf-incoming-row').classList.add('is-hidden');
    ufSession?.accept().catch((err) => { ufSetStatus(err.message); showToast(err.message); });
  });
  document.getElementById('uf-reject-btn')?.addEventListener('click', () => {
    document.getElementById('uf-incoming-row').classList.add('is-hidden');
    ufSession?.reject();
  });

  const ufCard = document.getElementById('ultra-file-card');
  const ufFileInput = document.getElementById('uf-file-input');
  function ufPickFile(f) {
    if (!f) return;
    ufSelectedFile = f;
    document.getElementById('uf-picked-name').textContent = `${f.name} (${window.WaterTubeUltraFile?.sizeText(f.size) || f.size})`;
  }
  ufFileInput?.addEventListener('change', (e) => ufPickFile(e.target.files[0]));
  ufCard?.addEventListener('dragover', (e) => {
    if (ufMode === 'send') e.preventDefault();
  });
  ufCard?.addEventListener('drop', (e) => {
    if (ufMode !== 'send') return;
    e.preventDefault();
    if (e.dataTransfer?.files?.[0]) ufPickFile(e.dataTransfer.files[0]);
  });
  document.getElementById('uf-send-btn')?.addEventListener('click', () => {
    const code = document.getElementById('uf-peer-input').value;
    if (!ufSelectedFile) return showToast('请先选择待发送文件');
    ufStartSession(ufSelectedFile, code);
  });
  document.getElementById('uf-cancel-btn')?.addEventListener('click', () => {
    if (ufSession) {
      ufSession.close();
      ufSession = null;
      ufResetUi();
      ufSetStatus('已中止传输');
    }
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
